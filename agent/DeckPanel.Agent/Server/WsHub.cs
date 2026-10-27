using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using DeckPanel.Agent.Actions;
using DeckPanel.Core.Actions;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Monitors;
using DeckPanel.Core.Pairing;
using DeckPanel.Core.Protocol;
using DeckPanel.Core.Security;
using DeckPanel.Core.State;

namespace DeckPanel.Agent.Server;

/// <summary>Все WebSocket-сессии панелей: приём команд, рассылка состояния.</summary>
public sealed partial class WsHub
{
    private readonly AgentState _state;
    private readonly PairingService _pairing;
    private readonly MetricsService _metrics;
    private readonly MixerService _mixer;
    private readonly MonitorsService _monitors;
    private readonly DeckPanel.Core.Tools.ToolsService _tools;
    private readonly DeckPanel.Core.Mic.MicService _mic;
    private readonly DeckPanel.Core.Weather.WeatherService _weather;
    private readonly DeckPanel.Core.Network.InternetMonitor _internet;
    private readonly DeckPanel.Core.Updates.UpdateService _update;
    private readonly ActionsService _actions;
    private readonly ObsActionHandler? _obsHandler;
    private readonly ILogger<WsHub> _log;
    private readonly ConcurrentDictionary<Guid, WsSession> _sessions = new();
    private readonly DeckPanel.Core.Alerts.AlertService _alerts;
    private readonly DeckPanel.Core.Schedule.ScheduleService _schedule;
    private readonly System.Threading.Timer _scheduleTimer;
    private readonly DeckPanel.Core.Assistant.AssistantLog _assistant;
    private readonly DeckPanel.Core.Alerts.MetricAlerts _metricAlerts;

    public WsHub(
        AgentState state,
        PairingService pairing,
        MetricsService metrics,
        MixerService mixer,
        MonitorsService monitors,
        DeckPanel.Core.Tools.ToolsService tools,
        DeckPanel.Core.Mic.MicService mic,
        DeckPanel.Core.Weather.WeatherService weather,
        DeckPanel.Core.Network.InternetMonitor internet,
        DeckPanel.Core.Updates.UpdateService update,
        DeckPanel.Core.Alerts.AlertService alerts,
        DeckPanel.Core.Assistant.AssistantLog assistant,
        DeckPanel.Core.Schedule.ScheduleService schedule,
        ActionsService actions,
        ObsActionHandler? obsHandler,
        ILogger<WsHub> log)
    {
        _state = state;
        _pairing = pairing;
        _metrics = metrics;
        _mixer = mixer;
        _monitors = monitors;
        _tools = tools;
        _mic = mic;
        _weather = weather;
        _internet=internet;
        _alerts = alerts;
        _schedule = schedule;
        _schedule.Changed += () => _ = BroadcastAsync(ScheduleSnapshot());
        _schedule.AlarmStarted += t => { BroadcastEvent(new AlarmMessage(t.Id, t.Title)); };
        _schedule.AlarmStopped += id => { BroadcastEvent(new AlarmStopMessage(id)); };
        // Ближайшие срабатывания «двигаются» со временем: раз в минуту обновляем их у всех
        _scheduleTimer = new System.Threading.Timer(_ => _ = BroadcastAsync(ScheduleSnapshot()), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        _assistant = assistant;
        _assistant.Changed += s => _ = BroadcastAsync(AssistantMessage.From(s));
        _metricAlerts = new DeckPanel.Core.Alerts.MetricAlerts(alerts, () => _state.Config.Alerts);
        _alerts.Raised += a => BroadcastEvent(AlertMessage.From(a));
        _alerts.Acknowledged += () => BroadcastEvent(new AlertAckMessage());
        _internet.Changed+=status=>_=BroadcastAsync(new{type="internet",state=status});
        _update = update;
        _update.StateChanged += u =>
        {
            _ = BroadcastAsync(UpdateMessage.From(u));
            if (u.Available && u.Latest is not null && _state.Config.Alerts.Update) _alerts.Raise(DeckPanel.Core.Alerts.AlertLevels.Info, "Доступно обновление", $"DeckPanel {u.Latest}. Установка в «Настройки → Основное».", "update:" + u.Latest, TimeSpan.FromHours(24));
        };
        _weather.Changed += w => _ = BroadcastAsync(WeatherMessage.From(w));
        _actions = actions;
        _obsHandler = obsHandler;
        _log = log;
        _state.Changed += s => _ = BroadcastAsync(s);
        _state.SnapshotChanged += snap => _ = BroadcastAsync(snap);
        _metrics.Sampled += OnMetricsSampled;
        _mixer.StateChanged += st => _ = BroadcastAsync(MixerMessage.From(st));
        _mixer.VuSampled += v => _ = BroadcastToStreamAsync(Streams.Vu, new VuMessage(v.Timestamp, v.Levels));
        _monitors.StateChanged += ms => _ = BroadcastAsync(MonitorsMessage.From(ms));
        _tools.StateChanged += ts => _ = BroadcastAsync(ToolsMessage.From(ts));
        _mic.StateChanged += ms => _ = BroadcastAsync(MicMessage.From(ms));
        _mic.MetersChanged += m => _ = BroadcastAsync(new MicMetersMessage(m.InputDb, m.OutputDb, m.ReductionDb, m.GateOpen));
        _actions.StateChanged += actMsg => _ = BroadcastAsync(actMsg);
    }

    private void OnMetricsSampled(MetricsSample sample)
    {
        _metricAlerts.Evaluate(sample);
        _ = BroadcastToStreamAsync(Streams.Metrics, new MetricsMessage(sample.Timestamp, sample.Values, sample.CoreLoads));
    }

    public int SessionCount => _sessions.Count;

    public async Task HandleAsync(WebSocket socket, IPAddress remote, CancellationToken ct)
    {
        var session = new WsSession(socket, remote);
        _sessions[session.Id] = session;
        _log.LogInformation("Панель подключилась: {Remote} ({Id})", remote, session.Id);

        var buffer = new byte[64 * 1024];
        try
        {
            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var text = await ReceiveTextAsync(socket, buffer, ct);
                if (text is null) break;
                await DispatchAsync(session, text, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException ex) { _log.LogDebug("WebSocket закрыт: {Message}", ex.Message); }
        catch (Exception ex) { _log.LogError(ex, "Ошибка сессии {Id}", session.Id); }
        finally
        {
            _sessions.TryRemove(session.Id, out _);
            if (session.RemoveStream(Streams.Metrics)) _metrics.Unsubscribe();
            if (session.RemoveStream(Streams.Vu)) _mixer.UnsubscribeVu();
            if (session.RemoveStream(Streams.Speech)) _metrics.Unsubscribe();
            session.SpeechReady = false;
            _log.LogInformation("Панель отключилась: {Remote} ({Id})", remote, session.Id);
            if (socket.State == WebSocketState.Open)
            {
                try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); }
                catch { /* сокет уже мог закрыться */ }
            }
        }
    }

    private async Task DispatchAsync(WsSession s, string text, CancellationToken ct)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text); }
        catch (JsonException)
        {
            await s.SendAsync(new ErrorMessage("bad_json", "Не удалось разобрать JSON"), ct);
            return;
        }

        using (doc)
        {
            var root = doc.RootElement;
            var type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            var id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;

            switch (type)
            {
                case MessageTypes.Ping:
                    await s.SendAsync(new PongMessage(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ct);
                    return;

                case MessageTypes.Hello:
                    await HandleHelloAsync(s, root, ct);
                    return;

                case MessageTypes.Pair:
                    await HandlePairAsync(s, root, id, ct);
                    return;
            }

            if (!s.Authenticated)
            {
                await s.SendAsync(new ErrorMessage("unauthorized", "Сначала подключитесь с PIN (pair)", id), ct);
                return;
            }

            switch (type)
            {
                case MessageTypes.GetSnapshot:
                    await s.SendAsync(_state.Snapshot(), ct);
                    await s.SendAsync(MixerMessage.From(_mixer.GetState()), ct);
                    await s.SendAsync(MonitorsMessage.From(_monitors.GetState()), ct);
                    await s.SendAsync(ToolsMessage.From(_tools.GetState()), ct);
            await s.SendAsync(MicMessage.From(_mic.GetState()), ct);
            if (_weather.Current is { } weather) await s.SendAsync(WeatherMessage.From(weather), ct);
            await s.SendAsync(UpdateMessage.From(_update.GetState()), ct);
            await s.SendAsync(AssistantMessage.From(_assistant.GetState()), ct);
            await s.SendAsync(SettingsSnapshot(), ct);                // общий вид часов и темы нужен сразу при подключении
            await s.SendAsync(ScheduleSnapshot(), ct);
            if (_schedule.ActiveAlarm is { } ringing) await s.SendAsync(new AlarmMessage(ringing.Id, ringing.Title), ct);   // будильник уже звонит: планшет, подключившийся позже, тоже зазвонит
                    await s.SendAsync(new ActionDescriptorsMessage(_actions.GetAllDescriptors()), ct);
                    await s.SendAsync(_actions.GetState(), ct);
                    break;

                case "settings_get":
                    await s.SendAsync(SettingsSnapshot(), ct);
                    break;
                case "internet_get":
                    await s.SendAsync(new{type="internet",state=_internet.Current},ct);
                    break;
                case "internet_check":
                    _ = _internet.CheckAsync();
                    await s.SendAsync(new{type="internet",state=_internet.Current},ct);
                    break;
                case "settings_set":
                    await ChangeSettingsAsync(s, root, id, ct);
                    break;
                case "screensaver_action":
                    await ScreensaverActionAsync(s, root, id, ct);
                    break;

                case MessageTypes.SetVolume:
                {
                    if (!TryChannelAndMix(root, out var channel, out var mix) || !root.TryGetProperty("value", out var v) || !v.TryGetDouble(out var value))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужны поля channel, mix и value (число 0..100)", id), ct);
                    else
                        _mixer.SetVolume(channel, mix, value);
                    break;
                }

                case MessageTypes.SetMute:
                {
                    if (!TryChannelAndMix(root, out var channel, out var mix) || !root.TryGetProperty("muted", out var m) || m.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужны поля channel, mix и muted (true или false)", id), ct);
                    else
                        _mixer.SetMute(channel, mix, m.GetBoolean());
                    break;
                }

                case MessageTypes.SetMix:
                {
                    var mix = root.TryGetProperty("mix", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                    if (!MixNames.IsValid(mix)) await s.SendAsync(new ErrorMessage("bad_request", "mix должен быть creator или audience", id), ct);
                    else _mixer.SetMix(mix!);
                    break;
                }

                case MessageTypes.SetLink:
                case MessageTypes.SetMuteAll:
                {
                    var key = type == MessageTypes.SetLink ? "link" : "muted";
                    if (!root.TryGetProperty(key, out var b) || b.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        await s.SendAsync(new ErrorMessage("bad_request", $"Нужно поле {key} (true или false)", id), ct);
                        break;
                    }
                    if (type == MessageTypes.SetLink) _mixer.SetLink(b.GetBoolean());
                    else _mixer.SetMuteAll(b.GetBoolean());
                    break;
                }

                case MessageTypes.AssignApp:
                {
                    var process = root.TryGetProperty("process", out var pr) && pr.ValueKind == JsonValueKind.String ? pr.GetString() : null;
                    var channel = root.TryGetProperty("channel", out var ch) && ch.ValueKind == JsonValueKind.String ? ch.GetString() : null;
                    if (process is null || channel is null || !_mixer.AssignApp(process, channel))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужны process и channel (известный канал, кроме микрофона)", id), ct);
                    break;
                }

                case MessageTypes.GetPairInfo:
                {
                    // Уже сопряжённое устройство (или ПК, которому доверяем) может показать PIN для следующего устройства
                    var pin = _pairing.CurrentPin ?? _pairing.IssuePin();
                    var addresses = LocalNetwork.Addresses().Select(a => $"{a}:{_state.Config.Port}").ToList();
                    await s.SendAsync(new PairInfoMessage(pin, _pairing.PinExpires.ToUnixTimeMilliseconds(), addresses), ct);
                    break;
                }

                case MessageTypes.SetAppOutput:
                {
                    var process = root.TryGetProperty("process", out var pr) && pr.ValueKind == JsonValueKind.String ? pr.GetString() : null;
                    var deviceId = root.TryGetProperty("deviceId", out var dv) && dv.ValueKind == JsonValueKind.String ? dv.GetString() : null;
                    if (process is null || !_mixer.SetAppOutput(process, deviceId))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужны process и deviceId (или null, чтобы вернуть устройство по умолчанию)", id), ct);
                    break;
                }

                case MessageTypes.SetApp:
                {
                    var process = root.TryGetProperty("process", out var pr) && pr.ValueKind == JsonValueKind.String ? pr.GetString() : null;
                    double? volume = root.TryGetProperty("volume", out var vo) && vo.ValueKind == JsonValueKind.Number ? vo.GetDouble() : null;
                    bool? muted = root.TryGetProperty("muted", out var mu) && mu.ValueKind is JsonValueKind.True or JsonValueKind.False ? mu.GetBoolean() : null;
                    var reset = root.TryGetProperty("reset", out var rs) && rs.ValueKind == JsonValueKind.True;
                    if (process is null || (!reset && volume is null && muted is null) || !_mixer.SetApp(process, volume, muted, reset))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужны process и одно из: volume (0..100), muted (true или false), reset (true)", id), ct);
                    break;
                }

                case MessageTypes.SetDefaultDevice:
                {
                    var devId = root.TryGetProperty("deviceId", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                    if (string.IsNullOrWhiteSpace(devId) || !_mixer.SetDefaultDevice(devId))
                        await s.SendAsync(new ErrorMessage("bad_request", "Не удалось установить устройство по умолчанию", id), ct);
                    break;
                }

                case MessageTypes.SetAudienceDevice:
                {
                    var devId = root.TryGetProperty("deviceId", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                    _mixer.SetAudienceDevice(devId);
                    break;
                }

                case MessageTypes.SetDeviceVolume:
                {
                    var devId = root.TryGetProperty("deviceId", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                    float? vol = null;
                    if (root.TryGetProperty("value", out var v) && v.TryGetDouble(out var dVal)) vol = (float)(dVal / 100.0);
                    else if (root.TryGetProperty("volume", out var v2) && v2.TryGetDouble(out var dVal2)) vol = (float)(dVal2 > 1.0 ? dVal2 / 100.0 : dVal2);

                    bool? muted = root.TryGetProperty("muted", out var m) && m.ValueKind is (JsonValueKind.True or JsonValueKind.False) ? m.GetBoolean() : null;
                    if (string.IsNullOrWhiteSpace(devId))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужен deviceId", id), ct);
                    else
                        _mixer.SetDeviceVolume(devId, vol, muted);
                    break;
                }

                case MessageTypes.SetPage:
                {
                    var pageId = root.TryGetProperty("pageId", out var p) ? p.GetString() : null;
                    if (pageId is null || !_state.SetPage(pageId))
                        await s.SendAsync(new ErrorMessage("not_found", "Страница не найдена", id), ct);
                    break;
                }

                case MessageTypes.SetProfile:
                {
                    var profileId = root.TryGetProperty("profileId", out var p) ? p.GetString() : null;
                    if (profileId is null || !_state.SetProfile(profileId))
                        await s.SendAsync(new ErrorMessage("not_found", "Профиль не найден", id), ct);
                    break;
                }

                case MessageTypes.CreateProfile:
                {
                    var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                    var copyId = root.TryGetProperty("copyFromProfileId", out var cp) && cp.ValueKind == JsonValueKind.String ? cp.GetString() : null;
                    var prof = _state.CreateProfile(name, copyId);
                    if (prof is null)
                        await s.SendAsync(new ErrorMessage("bad_request", "Не удалось создать профиль (лимит 12 профилей)", id), ct);
                    break;
                }

                case MessageTypes.RenameProfile:
                {
                    var profId = root.TryGetProperty("profileId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                    var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                    if (profId is null || name is null || !_state.RenameProfile(profId, name))
                        await s.SendAsync(new ErrorMessage("bad_request", "Не удалось переименовать профиль", id), ct);
                    break;
                }

                case MessageTypes.DuplicateProfile:
                {
                    var profId = root.TryGetProperty("profileId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                    var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                    if (profId is null || _state.DuplicateProfile(profId, name) is null)
                        await s.SendAsync(new ErrorMessage("bad_request", "Не удалось дублировать профиль", id), ct);
                    break;
                }

                case MessageTypes.DeleteProfile:
                {
                    var profId = root.TryGetProperty("profileId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                    if (profId is null || !_state.DeleteProfile(profId))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нельзя удалить единственный или несуществующий профиль", id), ct);
                    break;
                }

                case MessageTypes.CreatePage:
                {
                    var profId = root.TryGetProperty("profileId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                    var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                    var page = _state.CreatePage(profId, name);
                    if (page is null)
                        await s.SendAsync(new ErrorMessage("bad_request", "Не удалось создать страницу (лимит 8 страниц на профиль)", id), ct);
                    break;
                }

                case MessageTypes.RenamePage:
                {
                    var pageId = root.TryGetProperty("pageId", out var pg) && pg.ValueKind == JsonValueKind.String ? pg.GetString() : null;
                    var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                    var profId = root.TryGetProperty("profileId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                    if (pageId is null || name is null || !_state.RenamePage(pageId, name, profId))
                        await s.SendAsync(new ErrorMessage("bad_request", "Не удалось переименовать страницу", id), ct);
                    break;
                }

                case MessageTypes.DeletePage:
                {
                    var pageId = root.TryGetProperty("pageId", out var pg) && pg.ValueKind == JsonValueKind.String ? pg.GetString() : null;
                    var profId = root.TryGetProperty("profileId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                    if (pageId is null || !_state.DeletePage(pageId, profId))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нельзя удалить единственную страницу", id), ct);
                    break;
                }

                case MessageTypes.MovePage:
                {
                    var pageId = root.TryGetProperty("pageId", out var pg) && pg.ValueKind == JsonValueKind.String ? pg.GetString() : null;
                    var delta = root.TryGetProperty("delta", out var d) && d.TryGetInt32(out var dv) ? dv : 0;
                    var profId = root.TryGetProperty("profileId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                    if (pageId is null || delta == 0 || !_state.MovePage(pageId, delta, profId))
                        await s.SendAsync(new ErrorMessage("bad_request", "Не удалось переместить страницу", id), ct);
                    break;
                }

                case MessageTypes.GetMonitors:
                    _monitors.RequestRefresh(readDdc: true); // явная просьба: перечитать и DDC
                    await s.SendAsync(MonitorsMessage.From(_monitors.GetState()), ct);
                    break;

                case MessageTypes.ToolsScript:
                {
                    // op: add (path, name?), remove, start, stop, toggle, restart, autostart (value)
                    var op = root.TryGetProperty("op", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null;
                    var scriptId = root.TryGetProperty("id", out var sid) && sid.ValueKind == JsonValueKind.String ? sid.GetString() : null;
                    var path = root.TryGetProperty("path", out var pth) && pth.ValueKind == JsonValueKind.String ? pth.GetString() : null;
                    var nm = root.TryGetProperty("name", out var nme) && nme.ValueKind == JsonValueKind.String ? nme.GetString() : null;
                    var ok = op switch
                    {
                        "add" => path is not null && _tools.AddScript(path, nm) is not null,
                        "remove" => scriptId is not null && _tools.RemoveScript(scriptId),
                        "start" => scriptId is not null && _tools.StartScript(scriptId),
                        "stop" => scriptId is not null && _tools.StopScript(scriptId),
                        "toggle" => scriptId is not null && _tools.ToggleScript(scriptId),
                        "restart" => scriptId is not null && _tools.RestartScript(scriptId),
                        "autostart" => scriptId is not null && root.TryGetProperty("value", out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False && _tools.SetScriptAutoStart(scriptId, v.GetBoolean()),
                        _ => false,
                    };
                    if (!ok)
                        await s.SendAsync(new ErrorMessage("tools_failed", _tools.GetState().Notice ?? "Не удалось выполнить действие со скриптом", id), ct);
                    break;
                }

                case MessageTypes.MicConfigSet:
                {
                    if (root.TryGetProperty("config", out var cfgEl) && cfgEl.ValueKind == JsonValueKind.Object)
                    {
                        try
                        {
                            var cfg = JsonSerializer.Deserialize<DeckPanel.Core.Mic.MicConfig>(cfgEl.GetRawText(), ProtocolJson.Options);
                            if (cfg is not null) { _mic.SetConfig(cfg); break; }
                        }
                        catch (JsonException) { }
                    }
                    await s.SendAsync(new ErrorMessage("bad_request", "Нужен объект config с настройками микрофона", id), ct);
                    break;
                }

                case MessageTypes.MicPresetSet:
                {
                    var name = root.TryGetProperty("name", out var pn) && pn.ValueKind == JsonValueKind.String ? pn.GetString() : null;
                    if (name is null || !_mic.ApplyPreset(name))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужен name: clean, stream, call или podcast", id), ct);
                    break;
                }

                case MessageTypes.MicEnable:
                {
                    if (root.TryGetProperty("enabled", out var en) && en.ValueKind is JsonValueKind.True or JsonValueKind.False) _mic.SetEnabled(en.GetBoolean());
                    else await s.SendAsync(new ErrorMessage("bad_request", "Нужно поле enabled (true или false)", id), ct);
                    break;
                }

                case MessageTypes.ToolsClicker:
                {
                    var op = root.TryGetProperty("op", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null;
                    if (root.TryGetProperty("intervalMs", out var iv) && iv.TryGetInt32(out var interval))
                    {
                        var btn = root.TryGetProperty("button", out var bt) && bt.ValueKind == JsonValueKind.String ? bt.GetString()! : _tools.GetState().AutoClicker.Button;
                        if (!_tools.ConfigureClicker(interval, btn))
                            await s.SendAsync(new ErrorMessage("bad_request", "button должен быть left, right или middle", id), ct);
                    }
                    switch (op)
                    {
                        case "start": _tools.StartClicker(); break;
                        case "stop": _tools.StopClicker(); break;
                        case "toggle": _tools.ToggleClicker(); break;
                    }
                    break;
                }

                case MessageTypes.ToolsHotkeys:
                {
                    var list = new List<DeckPanel.Core.Tools.HotkeyBinding>();
                    if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in items.EnumerateArray())
                        {
                            var b = new DeckPanel.Core.Tools.HotkeyBinding
                            {
                                Id = item.TryGetProperty("id", out var hid) && hid.ValueKind == JsonValueKind.String ? hid.GetString() ?? "" : "",
                                Keys = item.TryGetProperty("keys", out var hk) && hk.ValueKind == JsonValueKind.String ? hk.GetString() ?? "" : "",
                                ActionType = item.TryGetProperty("actionType", out var ha) && ha.ValueKind == JsonValueKind.String ? ha.GetString() ?? "" : "",
                            };
                            if (item.TryGetProperty("params", out var hp) && hp.ValueKind == JsonValueKind.Object)
                                foreach (var kv in hp.EnumerateObject())
                                    if (kv.Value.ValueKind == JsonValueKind.String) b.Params[kv.Name] = kv.Value.GetString() ?? "";
                            list.Add(b);
                        }
                        _tools.SetHotkeys(list);
                    }
                    else await s.SendAsync(new ErrorMessage("bad_request", "Нужен массив items", id), ct);
                    break;
                }

                case MessageTypes.SetAppMouseLock:
                {
                    var process = root.TryGetProperty("process", out var pr) && pr.ValueKind == JsonValueKind.String ? pr.GetString() : null;
                    var hasOn = root.TryGetProperty("enabled", out var en) && en.ValueKind is JsonValueKind.True or JsonValueKind.False;
                    if (process is null || !hasOn || !_monitors.SetAppMouseLock(process, en.GetBoolean()))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужны process и enabled (true или false)", id), ct);
                    break;
                }

                case MessageTypes.SetAppMonitor:
                {
                    var process = root.TryGetProperty("process", out var pr) && pr.ValueKind == JsonValueKind.String ? pr.GetString() : null;
                    var monitorId = root.TryGetProperty("monitorId", out var mi) && mi.ValueKind == JsonValueKind.String ? mi.GetString() : null;
                    if (process is null || !_monitors.SetAppMonitor(process, monitorId))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужны process и monitorId известного монитора (или null, чтобы убрать привязку)", id), ct);
                    break;
                }

                case MessageTypes.MonitorCursor:
                case MessageTypes.MonitorPrimary:
                case MessageTypes.MonitorLock:
                case MessageTypes.MonitorDim:
                case MessageTypes.MonitorRelease:
                {
                    if (type == MessageTypes.MonitorRelease)
                    {
                        _monitors.ReleaseScreenTools();
                        break;
                    }

                    var hasId = root.TryGetProperty("monitorId", out var mid);
                    var monId = hasId && mid.ValueKind == JsonValueKind.String ? mid.GetString() : null;
                    // monitor_lock без monitorId (или с null) снимает замок
                    if (type == MessageTypes.MonitorLock && monId is null)
                    {
                        _monitors.LockCursor(null);
                        break;
                    }

                    var ok = monId is not null;
                    if (ok && type == MessageTypes.MonitorDim)
                    {
                        if (!root.TryGetProperty("value", out var dv) || !dv.TryGetInt32(out var dim)) ok = false;
                        else ok = _monitors.SetDim(monId!, dim);
                    }
                    else if (ok && type == MessageTypes.MonitorCursor) ok = _monitors.MoveCursorTo(monId!);
                    else if (ok && type == MessageTypes.MonitorPrimary) ok = _monitors.SetPrimary(monId!);
                    else if (ok && type == MessageTypes.MonitorLock) ok = _monitors.LockCursor(monId);

                    if (!ok)
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужен monitorId известного монитора (и value 0..100 для затемнения)", id), ct);
                    break;
                }

                case MessageTypes.UpdateCheck:
                    _ = _update.CheckAsync();
                    break;

                case MessageTypes.UpdateInstall:
                    _log.LogInformation("Установка обновления по запросу устройства");
                    _ = _update.InstallAsync();
                    break;

                case MessageTypes.SetBrightness:
                {
                    var monId = root.TryGetProperty("monitorId", out var mid) && mid.ValueKind == JsonValueKind.String ? mid.GetString() : null;
                    if (monId is null || !root.TryGetProperty("value", out var v) || !v.TryGetInt32(out var value))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужны monitorId и value (число 0..100)", id), ct);
                    else if (!_monitors.SetBrightness(monId, value))
                        await s.SendAsync(new ErrorMessage("unsupported", "Монитор не найден или не поддерживает регулировку яркости (DDC/CI)", id), ct);
                    break;
                }

                case MessageTypes.SetContrast:
                {
                    var monId = root.TryGetProperty("monitorId", out var mid) && mid.ValueKind == JsonValueKind.String ? mid.GetString() : null;
                    if (monId is null || !root.TryGetProperty("value", out var v) || !v.TryGetInt32(out var value))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужны monitorId и value (число 0..100)", id), ct);
                    else if (!_monitors.SetContrast(monId, value))
                        await s.SendAsync(new ErrorMessage("unsupported", "Монитор не найден или не поддерживает регулировку контраста (DDC/CI)", id), ct);
                    break;
                }

                case MessageTypes.SetMonitorInput:
                {
                    var monId = root.TryGetProperty("monitorId", out var mid) && mid.ValueKind == JsonValueKind.String ? mid.GetString() : null;
                    if (monId is null || !root.TryGetProperty("inputCode", out var code) || !code.TryGetInt32(out var inputCode))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужны monitorId и inputCode (число)", id), ct);
                    else if (!_monitors.SetInput(monId, inputCode))
                        await s.SendAsync(new ErrorMessage("unsupported", "Монитор не найден или не поддерживает такой вход", id), ct);
                    break;
                }

                case MessageTypes.SetDisplayTopology:
                {
                    var top = root.TryGetProperty("topology", out var tEl) && tEl.ValueKind == JsonValueKind.String ? tEl.GetString() : null;
                    if (top is null || !_monitors.SetTopology(top))
                        await s.SendAsync(new ErrorMessage("bad_request", "Неверная топология дисплея", id), ct);
                    break;
                }

                case MessageTypes.SaveDisplayProfile:
                {
                    var name = root.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String ? nEl.GetString() : null;
                    if (string.IsNullOrWhiteSpace(name) || !_monitors.SaveProfile(name))
                        await s.SendAsync(new ErrorMessage("bad_request", "Не удалось сохранить профиль дисплеев", id), ct);
                    break;
                }

                case MessageTypes.ApplyDisplayProfile:
                {
                    var profId = root.TryGetProperty("profileId", out var pEl) && pEl.ValueKind == JsonValueKind.String ? pEl.GetString() : null;
                    if (profId is null || !_monitors.ApplyProfile(profId))
                        await s.SendAsync(new ErrorMessage("not_found", "Профиль дисплеев не найден", id), ct);
                    break;
                }

                case MessageTypes.DeleteDisplayProfile:
                {
                    var profId = root.TryGetProperty("profileId", out var pEl) && pEl.ValueKind == JsonValueKind.String ? pEl.GetString() : null;
                    if (profId is null || !_monitors.DeleteProfile(profId))
                        await s.SendAsync(new ErrorMessage("not_found", "Профиль дисплеев не найден", id), ct);
                    break;
                }

                case MessageTypes.GetActionDescriptors:
                    await s.SendAsync(new ActionDescriptorsMessage(_actions.GetAllDescriptors()), ct);
                    break;

                case MessageTypes.RunAction:
                {
                    if (root.TryGetProperty("slotIndex", out var si) && si.TryGetInt32(out var slotIdx))
                    {
                        var res = await _actions.ExecuteSlotAsync(slotIdx, ct);
                        await s.SendAsync(new ActionResultMessage(res.Success, res.Error, id), ct);
                    }
                    else if (root.TryGetProperty("actionType", out var at) && at.ValueKind == JsonValueKind.String)
                    {
                        var pDict = new Dictionary<string, string>();
                        if (root.TryGetProperty("params", out var pObj) && pObj.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var prop in pObj.EnumerateObject())
                                pDict[prop.Name] = prop.Value.ToString();
                        }
                        var actionKind = at.GetString() ?? "";
                        if (!ActionPolicy.TryPrepareDirectRun(actionKind, pDict, out var safeType, out var safeParams))
                        {
                            // Запуск программ, нажатие клавиш и питание можно вызывать только из настроенных слотов,
                            // а не произвольным запросом с произвольными параметрами.
                            _log.LogWarning("Прямой запуск действия «{Type}» отклонён (клиент {Client})", actionKind, s.ClientName);
                            await s.SendAsync(new ErrorMessage("forbidden", "Это действие можно запускать только из слота", id), ct);
                            break;
                        }
                        var res = await _actions.ExecuteActionAsync(safeType, safeParams, ct);
                        await s.SendAsync(new ActionResultMessage(res.Success, res.Error, id), ct);
                    }
                    else
                    {
                        await s.SendAsync(new ErrorMessage("bad_request", "Нужен slotIndex или actionType", id), ct);
                    }
                    break;
                }

                case MessageTypes.SetActionSlot:
                {
                    var pageId = root.TryGetProperty("pageId", out var pg) && pg.ValueKind == JsonValueKind.String ? pg.GetString() : null;
                    var index = root.TryGetProperty("index", out var idx) && idx.TryGetInt32(out var iVal) ? iVal : -1;
                    var actionType = root.TryGetProperty("actionType", out var aType) && aType.ValueKind == JsonValueKind.String ? aType.GetString() : null;
                    var name = root.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString() ?? "" : "";
                    var icon = root.TryGetProperty("icon", out var ic) && ic.ValueKind == JsonValueKind.String ? ic.GetString() ?? "" : "";

                    var pDict = new Dictionary<string, string>();
                    if (root.TryGetProperty("params", out var pObj) && pObj.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in pObj.EnumerateObject())
                            pDict[prop.Name] = prop.Value.ToString();
                    }

                    if (pageId is null || index < 0 || !_actions.SetActionSlot(pageId, index, actionType, name, icon, pDict))
                    {
                        await s.SendAsync(new ErrorMessage("bad_request", "Не удалось настроить слот действия", id), ct);
                    }
                    break;
                }

                case MessageTypes.SetTrackSlot:
                {
                    var pageId = root.TryGetProperty("pageId", out var pg) && pg.ValueKind == JsonValueKind.String ? pg.GetString() : null;
                    var index = root.TryGetProperty("index", out var idx) && idx.TryGetInt32(out var iVal) ? iVal : -1;
                    var channel = root.TryGetProperty("channel", out var ch) && ch.ValueKind == JsonValueKind.String ? ch.GetString() : null;
                    var name = root.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString() ?? "" : "";
                    var icon = root.TryGetProperty("icon", out var ic) && ic.ValueKind == JsonValueKind.String ? ic.GetString() ?? "" : "";
                    var color = root.TryGetProperty("color", out var cl) && cl.ValueKind == JsonValueKind.String ? cl.GetString() ?? "" : "";

                    if (pageId is null || index < 0 || !_state.SetTrackSlot(pageId, index, channel, name, icon, color))
                    {
                        await s.SendAsync(new ErrorMessage("bad_request", "Не удалось настроить слот трека", id), ct);
                    }
                    break;
                }

                case "speech_ready":                              // планшет: звук разрешён (первое касание экрана)
                    s.SpeechReady = true;
                    _log.LogInformation("Планшет {Remote}: звук для озвучки Ирины разрешён", s.Remote);
                    break;

                case "schedule_get":
                    await s.SendAsync(ScheduleSnapshot(), ct);
                    if (_schedule.ActiveAlarm is { } active) await s.SendAsync(new AlarmMessage(active.Id, active.Title), ct);   // планшет подключился, пока будильник звонит
                    break;

                case "schedule_set":
                    try
                    {
                        var json = root.GetProperty("task").GetRawText();
                        var task = System.Text.Json.JsonSerializer.Deserialize<DeckPanel.Core.Schedule.ScheduleTask>(json, ProtocolJson.Options) ?? throw new ArgumentException("Пустая задача");
                        _schedule.Upsert(task);
                    }
                    catch (Exception e) when (e is ArgumentException or JsonException or KeyNotFoundException or InvalidOperationException)
                    { await s.SendAsync(new ErrorMessage("bad_request", e is ArgumentException ? e.Message : "Проверьте задачу", id), ct); }
                    break;

                case "schedule_delete":
                    if (root.TryGetProperty("id", out var taskIdEl) && taskIdEl.ValueKind == JsonValueKind.String) _schedule.Delete(taskIdEl.GetString() ?? "");
                    break;

                case "alarm_dismiss":
                    _schedule.StopAlarm();
                    break;

                case "alarm_snooze":
                {
                    var current = _schedule.ActiveAlarm;
                    if (current is not null) { _schedule.Snooze(current.Id, DateTimeOffset.UtcNow); _schedule.StopAlarm(); }
                    break;
                }

                case "monitor_preset_save":
                    if (root.TryGetProperty("name", out var presetName) && presetName.ValueKind == JsonValueKind.String && !_monitors.SaveImagePreset(presetName.GetString() ?? ""))
                        await s.SendAsync(new ErrorMessage("bad_request", "Нечего сохранять: нет мониторов с регулировкой яркости, контраста или входа", id), ct);
                    break;

                case "monitor_preset_apply":
                    if (root.TryGetProperty("id", out var applyId) && applyId.ValueKind == JsonValueKind.String) _monitors.ApplyImagePreset(applyId.GetString() ?? "");
                    break;

                case "monitor_preset_delete":
                    if (root.TryGetProperty("id", out var deleteId) && deleteId.ValueKind == JsonValueKind.String) _monitors.DeleteImagePreset(deleteId.GetString() ?? "");
                    break;

                case "monitor_identify":
                    _monitors.IdentifyMonitors();
                    break;

                case "monitor_match_brightness":
                    _monitors.MatchBrightness();
                    break;

                case "monitor_link":
                    if (root.TryGetProperty("enabled", out var linkValue) && linkValue.ValueKind is JsonValueKind.True or JsonValueKind.False) _monitors.SetLinkBrightness(linkValue.GetBoolean());
                    break;

                case "alert_ack":                                  // планшет: коснулись баннера или знака
                    _alerts.Acknowledge();
                    break;

                case MessageTypes.ObsConnect:
                {
                    var url = root.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                    var pwd = root.TryGetProperty("password", out var pw) && pw.ValueKind == JsonValueKind.String ? pw.GetString() : null;
                    if (url is not null && !UrlPolicy.IsAllowedObsUrl(url))
                    {
                        await s.SendAsync(new ErrorMessage("bad_request", "Адрес OBS должен быть ws:// или wss:// на localhost, имя в локальной сети или частный IP", id), ct);
                        break;
                    }
                    _obsHandler?.Configure(url, pwd);
                    break;
                }

                case MessageTypes.Subscribe:
                case MessageTypes.Unsubscribe:
                    await HandleSubscriptionAsync(s, root, type == MessageTypes.Subscribe, id, ct);
                    break;

                default:
                    await s.SendAsync(new ErrorMessage("unknown_type", $"Неизвестный тип сообщения: {type}", id), ct);
                    break;
            }
        }
    }

    private async Task HandleSubscriptionAsync(WsSession s, JsonElement root, bool subscribe, string? id, CancellationToken ct)
    {
        if (!root.TryGetProperty("streams", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            await s.SendAsync(new ErrorMessage("bad_request", "Нужно поле streams: массив имён потоков", id), ct);
            return;
        }

        foreach (var el in arr.EnumerateArray())
        {
            var name = el.ValueKind == JsonValueKind.String ? el.GetString() : null;
            switch (name)
            {
                case Streams.Metrics when subscribe:
                    if (!s.AddStream(Streams.Metrics)) break; // уже подписан
                    _metrics.Subscribe();
                    // Первый замер может занять секунды. Не блокируем цикл приёма: ping и другие команды должны отвечать сразу.
                    _ = SendMetricsInfoAsync(s, ct);
                    break;

                case Streams.Metrics:
                    if (s.RemoveStream(Streams.Metrics)) _metrics.Unsubscribe();
                    break;

                case Streams.Vu when subscribe:
                    if (s.AddStream(Streams.Vu)) _mixer.SubscribeVu();
                    break;

                case Streams.Vu:
                    if (s.RemoveStream(Streams.Vu)) _mixer.UnsubscribeVu();
                    break;

                // Планшет, который озвучивает Ирину и показывает предупреждения: заодно держим подписку на показатели для правил перегрева
                case Streams.Speech when subscribe:
                    if (s.AddStream(Streams.Speech)) _metrics.Subscribe();
                    break;

                case Streams.Speech:
                    if (s.RemoveStream(Streams.Speech)) _metrics.Unsubscribe();
                    break;

                default:
                    await s.SendAsync(new ErrorMessage("unknown_stream", $"Неизвестный поток: {name}", id), ct);
                    break;
            }
        }
    }

    private static bool TryChannelAndMix(JsonElement root, out string channel, out string mix)
    {
        channel = root.TryGetProperty("channel", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : "";
        mix = root.TryGetProperty("mix", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() ?? "" : "";
        return channel.Length > 0 && MixNames.IsValid(mix);
    }

    private async Task SendMetricsInfoAsync(WsSession s, CancellationToken ct)
    {
        try
        {
            var first = await _metrics.WaitForSampleAsync(TimeSpan.FromSeconds(8), ct);
            if (!s.HasStream(Streams.Metrics)) return; // успели отписаться
            await s.SendAsync(new MetricsInfoMessage(_metrics.Info, BuildCatalog(_metrics.Info), _metrics.Warnings), ct);
            if (first is not null)
                await s.SendAsync(new MetricsMessage(first.Timestamp, first.Values, first.CoreLoads), ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _log.LogDebug("metrics_info не отправлен в {Id}: {Message}", s.Id, ex.Message); }
    }

    internal static IReadOnlyList<MetricDef> BuildCatalog(HardwareInfo info) =>
        MetricCatalog.Fixed.Concat(info.Drives.Select(d => MetricCatalog.DiskUsed(d.Letter))).ToList();

    // Раннер CI работает от администратора, и smoke-тесты подключаются с localhost без сопряжения. Только для такого запуска
    // переменная окружения снимает ограничение. Обычному пользователю она не нужна и не должна задаваться.
    private static bool AgentCountsAsElevated() =>
        Elevation.IsAdministrator() && Environment.GetEnvironmentVariable("DECKPANEL_CI_TRUST_LOCALHOST") != "1";

    private async Task HandleHelloAsync(WsSession s, JsonElement root, CancellationToken ct)
    {
        s.ClientName = root.TryGetProperty("clientName", out var n) ? n.GetString() ?? "" : "";
        var token = root.TryGetProperty("token", out var tk) ? tk.GetString() : null;

        if (AuthPolicy.IsLocalTrusted(s.Remote, AgentCountsAsElevated(), _state.Config.Security))
        {
            // Панель на самом ПК доверенная: сопряжение не требуется. Это отключено, если агент запущен от администратора
            // (иначе любой локальный процесс управлял бы им с повышенными правами) или выключено в security.trustLocalhost.
            s.Authenticated = true;
            s.DeviceId = "local";
        }
        else if (_pairing.Validate(_state.Config, token) is { } device)
        {
            s.Authenticated = true;
            s.DeviceId = device.Id;
            _state.Persist(); // обновили LastSeen
        }

        // Токена нет или он потерян (очистили данные, переустановили приложение): устройство, которое уже подключалось, узнаём по MAC-адресу
        PairResult? recognized = null;
        if (!s.Authenticated && _state.Config.Security.TrustKnownMac && NetworkMac.Lookup(s.Remote) is { } mac)
        {
            recognized = _pairing.RecognizeByMac(_state.Config, mac);
            if (recognized is { Success: true })
            {
                s.Authenticated = true;
                s.DeviceId = recognized.Device!.Id;
                _state.Persist();
                _log.LogInformation("Устройство «{Name}» узнано по MAC-адресу, подключение без PIN ({Remote})", recognized.Device.Name, s.Remote);
            }
        }

        var agent = new AgentInfo(_state.Config.AgentName, _state.Version, _state.Config.Port);
        await s.SendAsync(new WelcomeMessage(agent, s.Authenticated, s.DeviceId), ct);
        // Узнанное устройство получает новый токен: дальше оно подключается по нему, как после обычного PIN
        if (recognized is { Success: true }) await s.SendAsync(new PairedMessage(recognized.Token!, recognized.Device!.Id), ct);
        if (s.Authenticated)
        {
            await s.SendAsync(_state.Snapshot(), ct);
            await s.SendAsync(MixerMessage.From(_mixer.GetState()), ct);
            await s.SendAsync(MonitorsMessage.From(_monitors.GetState()), ct);
            await s.SendAsync(ToolsMessage.From(_tools.GetState()), ct);
            await s.SendAsync(MicMessage.From(_mic.GetState()), ct);
            if (_weather.Current is { } weather) await s.SendAsync(WeatherMessage.From(weather), ct);
            await s.SendAsync(UpdateMessage.From(_update.GetState()), ct);
            await s.SendAsync(new ActionDescriptorsMessage(_actions.GetAllDescriptors()), ct);
            await s.SendAsync(_actions.GetState(), ct);
        }
    }

    private async Task HandlePairAsync(WsSession s, JsonElement root, string? id, CancellationToken ct)
    {
        var pin = root.TryGetProperty("pin", out var p) ? p.GetString() ?? "" : "";
        var name = root.TryGetProperty("clientName", out var n) ? n.GetString() ?? s.ClientName : s.ClientName;

        var result = _pairing.TryPair(_state.Config, pin, name, NetworkMac.Lookup(s.Remote));
        if (!result.Success)
        {
            _log.LogWarning("Неудачная попытка подключения с {Remote}: {Code}", s.Remote, result.ErrorCode);
            await s.SendAsync(new ErrorMessage(result.ErrorCode!, result.ErrorMessage!, id), ct);
            return;
        }

        _state.Persist();
        s.Authenticated = true;
        s.DeviceId = result.Device!.Id;
        _log.LogInformation("Сопряжена панель «{Name}» с {Remote}", result.Device.Name, s.Remote);
        await s.SendAsync(new PairedMessage(result.Token!, result.Device.Id), ct);
        await s.SendAsync(_state.Snapshot(), ct);
        await s.SendAsync(MixerMessage.From(_mixer.GetState()), ct);
        await s.SendAsync(MonitorsMessage.From(_monitors.GetState()), ct);
        await s.SendAsync(ToolsMessage.From(_tools.GetState()), ct);
            await s.SendAsync(MicMessage.From(_mic.GetState()), ct);
            if (_weather.Current is { } weather) await s.SendAsync(WeatherMessage.From(weather), ct);
            await s.SendAsync(UpdateMessage.From(_update.GetState()), ct);
        await s.SendAsync(new ActionDescriptorsMessage(_actions.GetAllDescriptors()), ct);
        await s.SendAsync(_actions.GetState(), ct);
    }

    private ScheduleMessage ScheduleSnapshot()
    {
        var now = DateTime.Now;
        var tasks = _schedule.List().Select(t => new ScheduleItem(t.Id, t.Title, t.Kind, t.Time, t.Date, t.Repeat, t.Days, t.Command, t.Enabled)).ToList();
        var upcoming = _schedule.Upcoming(now).Select(u => new UpcomingItem(u.Task.Id, u.Task.Title, u.Task.Kind, new DateTimeOffset(u.At).ToUnixTimeMilliseconds())).ToList();
        return new ScheduleMessage(tasks, upcoming, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public Task BroadcastAsync<T>(T message)
    {
        var json = ProtocolJson.Serialize(message);
        var key = "state:" + typeof(T).FullName;
        foreach (var session in _sessions.Values)
            if (session.Authenticated) session.QueueLatest(key, json);
        return Task.CompletedTask;
    }

    /// <summary>Разовое событие (озвучка, предупреждение) для подписанных на speech; каждое доставляется, без слияния. Возвращает число получателей.</summary>
    public int BroadcastEvent<T>(T message, bool needsAudio = false)
    {
        var json = ProtocolJson.Serialize(message);
        var delivered = 0;
        foreach (var session in _sessions.Values)
        {
            if (!session.Authenticated || !session.HasStream(Streams.Speech)) continue;
            if (needsAudio && !session.SpeechReady) continue;     // звук не разрешён: Ирина заговорит на ПК, а не в пустоту
            session.QueueLatest("event:" + Guid.NewGuid().ToString("N"), json);
            delivered++;
        }
        return delivered;
    }

    public Task BroadcastToStreamAsync<T>(string stream, T message)
    {
        var json = ProtocolJson.Serialize(message);
        foreach (var session in _sessions.Values)
            if (session.Authenticated && session.HasStream(stream)) session.QueueLatest("stream:" + stream, json);
        return Task.CompletedTask;
    }

    private static async Task<string?> ReceiveTextAsync(WebSocket socket, byte[] buffer, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) break;
            if (ms.Length > 1024 * 1024) throw new WebSocketException("Сообщение больше 1 МБ");
        }
        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }
}
