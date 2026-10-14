using System.Globalization;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Models;
using DeckPanel.Core.Protocol;
using DeckPanel.Core.State;

namespace DeckPanel.Core.Actions;

/// <summary>
/// Главный сервис действий и плагинов: координирует обработчики (OBS, медиа SMTC, хоткеи, систему),
/// вычисляет динамическое состояние слотов на активной странице и рассылает обновления клиентам.
/// </summary>
public sealed class ActionsService : IDisposable
{
    private readonly AgentState _agentState;
    private readonly MixerService _mixer;
    private readonly MetricsService? _metrics;
    private readonly List<IActionHandler> _handlers = new();
    private readonly object _sync = new();

    private MetricsSample? _lastMetricsSample;
    private bool _subscribedToMetrics;
    private MediaState? _media;
    private ObsState? _obs;
    private DiscordState? _discord;

    public event Action<ActionsStateMessage>? StateChanged;

    public ActionsService(AgentState agentState, MixerService mixer, MetricsService? metrics = null)
    {
        _agentState = agentState;
        _mixer = mixer;
        _metrics = metrics;

        if (_metrics is not null)
        {
            _metrics.Sampled += sample =>
            {
                _lastMetricsSample = sample;
                if (HasAnyMetricSlots())
                {
                    NotifyStateChanged();
                }
            };
        }

        _mixer.StateChanged += _ => NotifyStateChanged();
        _agentState.Changed += _ =>
        {
            EnsureMetricsSubscription();
            NotifyStateChanged();
        };

        EnsureMetricsSubscription();
    }

    public void RegisterHandler(IActionHandler handler)
    {
        lock (_sync)
        {
            _handlers.Add(handler);
        }
        NotifyStateChanged();
    }

    public IReadOnlyList<ActionDescriptor> GetAllDescriptors()
    {
        lock (_sync)
        {
            return _handlers.SelectMany(h => h.Descriptors).ToList();
        }
    }

    public MediaState? Media => _media;
    public ObsState? Obs => _obs;
    public DiscordState? Discord => _discord;

    public void UpdateMediaState(MediaState? media)
    {
        _media = media;
        NotifyStateChanged();
    }

    public void UpdateObsState(ObsState? obs)
    {
        _obs = obs;
        NotifyStateChanged();
    }

    public void UpdateDiscordState(DiscordState? discord)
    {
        _discord = discord;
        NotifyStateChanged();
    }

    public ActionsStateMessage GetState()
    {
        var slots = new Dictionary<int, ActionSlotState>();
        var activePage = _agentState.Config.Profiles
            .FirstOrDefault(p => p.Id == _agentState.Config.ActiveProfileId)?.Pages
            .FirstOrDefault(p => p.Id == _agentState.Config.Profiles.FirstOrDefault(x => x.Id == _agentState.Config.ActiveProfileId)?.ActivePageId);

        var mixerState = _mixer.GetState();

        if (activePage is not null)
        {
            foreach (var s in activePage.Actions)
            {
                if (string.IsNullOrEmpty(s.ActionType)) continue;

                bool active = false;
                string? subtitle = null;
                string? icon = null;

                switch (s.ActionType)
                {
                    case "media.play_pause":
                        active = _media?.IsPlaying ?? false;
                        icon = active ? "⏸" : "▶";
                        subtitle = _media?.Title;
                        break;

                    case "obs.stream_toggle":
                        active = _obs?.Streaming ?? false;
                        subtitle = active ? "В эфире" : "Остановлен";
                        break;

                    case "obs.record_toggle":
                        active = _obs?.Recording ?? false;
                        subtitle = active ? "Запись" : "Остановлена";
                        break;

                    case "obs.scene":
                        s.Params.TryGetValue("scene", out var targetScene);
                        active = !string.IsNullOrEmpty(targetScene) && string.Equals(targetScene, _obs?.CurrentScene, StringComparison.OrdinalIgnoreCase);
                        subtitle = active ? "Активна" : null;
                        break;

                    case "audio.mute_all":
                        active = mixerState.MuteAll;
                        subtitle = active ? "Звук выкл" : null;
                        break;

                    case "audio.mute_channel":
                        s.Params.TryGetValue("channel", out var ch);
                        if (!string.IsNullOrEmpty(ch))
                        {
                            var chan = mixerState.Channels.FirstOrDefault(c => c.Id == ch);
                            active = chan?.CreatorMuted ?? false;
                            subtitle = active ? "Muted" : null;
                        }
                        break;

                    case "audio.toggle_device":
                        subtitle = mixerState.Device;
                        break;

                    case "audio.switch_device":
                        s.Params.TryGetValue("deviceId", out var targetDev);
                        active = !string.IsNullOrEmpty(targetDev) && mixerState.Devices?.FirstOrDefault(d => d.Id == targetDev)?.IsDefault == true;
                        subtitle = active ? "Активно" : null;
                        break;

                    case "audio.set_audience_device":
                        s.Params.TryGetValue("deviceId", out var targetAud);
                        active = !string.IsNullOrEmpty(targetAud) && mixerState.AudienceDeviceId == targetAud;
                        subtitle = active ? "Audience" : null;
                        break;

                    case "discord.mute_toggle":
                        active = _discord?.Muted ?? false;
                        icon = active ? "🔇" : "🎙️";
                        subtitle = active ? "Muted" : (_discord?.Connected == true ? "Вкл" : "Хоткей");
                        break;

                    case "discord.deafen_toggle":
                        active = _discord?.Deafened ?? false;
                        icon = active ? "🔕" : "🎧";
                        subtitle = active ? "Заглушен" : (_discord?.Connected == true ? "Вкл" : "Хоткей");
                        break;

                    case "discord.push_to_mute":
                        icon = "🤫";
                        subtitle = "Push-to-Mute";
                        break;

                    case "discord.push_to_talk":
                        icon = "🗣️";
                        subtitle = "Push-to-Talk";
                        break;

                    case var t when t.StartsWith("metric."):
                        FormatMetricSlot(t, s.Params, out active, out subtitle, out var dynIcon);
                        if (!string.IsNullOrEmpty(dynIcon)) icon = dynIcon;
                        break;
                }

                slots[s.Index] = new ActionSlotState(active, s.Name, subtitle, icon);
            }
        }

        return new ActionsStateMessage(_media, _obs, slots, _discord);
    }

    public void NotifyStateChanged()
    {
        StateChanged?.Invoke(GetState());
    }

    public async Task<ActionResult> ExecuteActionAsync(
        string actionType,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(actionType))
            return new ActionResult(false, "Не указан тип действия");

        // Поддержка алиасов (двоеточие вместо точки, префикс builtin:)
        actionType = actionType.Replace(':', '.');
        if (actionType.StartsWith("builtin.")) actionType = actionType["builtin.".Length..];
        if (actionType == "obs.scene_switch") actionType = "obs.scene";
        if (actionType == "audio.toggle_link") actionType = "audio.link_toggle";

        // Встроенные действия агента: переключение страниц и профилей
        if (actionType == "navigation.page")
        {
            if (parameters.TryGetValue("pageId", out var pId) && _agentState.SetPage(pId))
                return new ActionResult(true);
            return new ActionResult(false, "Страница не найдена");
        }
        if (actionType == "navigation.profile")
        {
            if (parameters.TryGetValue("profileId", out var prId) && _agentState.SetProfile(prId))
                return new ActionResult(true);
            return new ActionResult(false, "Профиль не найден");
        }

        // Действия со звуком через MixerService
        if (actionType == "audio.mute_all")
        {
            var st = _mixer.GetState();
            _mixer.SetMuteAll(!st.MuteAll);
            return new ActionResult(true);
        }
        if (actionType == "audio.link_toggle")
        {
            var st = _mixer.GetState();
            _mixer.SetLink(!st.Link);
            return new ActionResult(true);
        }
        if (actionType == "audio.mute_channel")
        {
            if (parameters.TryGetValue("channel", out var ch))
            {
                var st = _mixer.GetState();
                var chan = st.Channels.FirstOrDefault(c => c.Id == ch);
                if (chan is not null)
                {
                    _mixer.SetMute(ch, "creator", !chan.CreatorMuted);
                    return new ActionResult(true);
                }
            }
            return new ActionResult(false, "Канал не найден");
        }
        if (actionType == "audio.switch_device")
        {
            if (parameters.TryGetValue("deviceId", out var devId) && _mixer.SetDefaultDevice(devId))
                return new ActionResult(true);
            return new ActionResult(false, "Не удалось переключить устройство");
        }
        if (actionType == "audio.toggle_device")
        {
            var devs = _mixer.GetDevices().Where(d => d.Flow == "render").ToList();
            if (devs.Count <= 1) return new ActionResult(true);
            var currentIdx = devs.FindIndex(d => d.IsDefault);
            var nextIdx = (currentIdx + 1) % devs.Count;
            if (_mixer.SetDefaultDevice(devs[nextIdx].Id))
                return new ActionResult(true);
            return new ActionResult(false, "Не удалось переключить устройство");
        }
        if (actionType == "audio.set_audience_device")
        {
            parameters.TryGetValue("deviceId", out var devId);
            _mixer.SetAudienceDevice(devId);
            return new ActionResult(true);
        }

        // Делегируем зарегистрированным обработчикам
        List<IActionHandler> handlers;
        lock (_sync)
        {
            handlers = _handlers.ToList();
        }

        foreach (var h in handlers)
        {
            if (h.Descriptors.Any(d => d.Type == actionType))
            {
                return await h.ExecuteAsync(actionType, parameters, ct);
            }
        }

        return new ActionResult(false, $"Не найден обработчик для действия: {actionType}");
    }

    public async Task<ActionResult> ExecuteSlotAsync(int slotIndex, CancellationToken ct = default)
    {
        var activePage = _agentState.Config.Profiles
            .FirstOrDefault(p => p.Id == _agentState.Config.ActiveProfileId)?.Pages
            .FirstOrDefault(p => p.Id == _agentState.Config.Profiles.FirstOrDefault(x => x.Id == _agentState.Config.ActiveProfileId)?.ActivePageId);

        var slot = activePage?.Actions.FirstOrDefault(a => a.Index == slotIndex);
        if (slot is null || string.IsNullOrEmpty(slot.ActionType))
            return new ActionResult(false, "Слот пуст");

        return await ExecuteActionAsync(slot.ActionType, slot.Params, ct);
    }

    public bool SetActionSlot(
        string pageId,
        int index,
        string? actionType,
        string name,
        string icon,
        Dictionary<string, string> parameters)
    {
        foreach (var prof in _agentState.Config.Profiles)
        {
            var page = prof.Pages.FirstOrDefault(p => p.Id == pageId);
            if (page is not null)
            {
                var slot = page.Actions.FirstOrDefault(a => a.Index == index);
                if (slot is null)
                {
                    slot = new ActionSlot { Index = index };
                    page.Actions.Add(slot);
                }
                slot.ActionType = actionType;
                slot.Name = name;
                slot.Icon = icon;
                slot.Params = parameters ?? new Dictionary<string, string>();
                _agentState.Persist();
                EnsureMetricsSubscription();
                NotifyStateChanged();
                return true;
            }
        }
        return false;
    }

    private bool HasAnyMetricSlots()
    {
        var activePage = _agentState.Config.Profiles
            .FirstOrDefault(p => p.Id == _agentState.Config.ActiveProfileId)?.Pages
            .FirstOrDefault(p => p.Id == _agentState.Config.Profiles.FirstOrDefault(x => x.Id == _agentState.Config.ActiveProfileId)?.ActivePageId);

        if (activePage is null) return false;

        return activePage.Actions.Any(a => !string.IsNullOrEmpty(a.ActionType) && a.ActionType.StartsWith("metric.")) ||
               activePage.Tracks.Any(t => !string.IsNullOrEmpty(t.Channel) && t.Channel.StartsWith("metric:"));
    }

    private void EnsureMetricsSubscription()
    {
        if (_metrics is null) return;
        var needs = HasAnyMetricSlots();
        if (needs && !_subscribedToMetrics)
        {
            _metrics.Subscribe();
            _subscribedToMetrics = true;
        }
        else if (!needs && _subscribedToMetrics)
        {
            _metrics.Unsubscribe();
            _subscribedToMetrics = false;
        }
    }

    private void FormatMetricSlot(
        string actionType,
        IReadOnlyDictionary<string, string> parameters,
        out bool active,
        out string? subtitle,
        out string? icon)
    {
        active = false;
        subtitle = "...";
        icon = null;

        var sample = _lastMetricsSample ?? _metrics?.Last;
        if (sample is null) return;

        switch (actionType)
        {
            case "metric.cpu_load":
                if (sample.Values.TryGetValue(MetricCatalog.CpuLoad, out var cpuLoad) && cpuLoad is not null)
                {
                    subtitle = $"{cpuLoad.Value:0}%";
                    active = cpuLoad.Value >= 85;
                }
                break;

            case "metric.cpu_temp":
                if (sample.Values.TryGetValue(MetricCatalog.CpuTemp, out var cpuTemp) && cpuTemp is not null)
                {
                    subtitle = $"{cpuTemp.Value:0}°C";
                    active = cpuTemp.Value >= 80;
                    if (cpuTemp.Value >= 85) icon = "🔥";
                }
                break;

            case "metric.gpu_load":
                if (sample.Values.TryGetValue(MetricCatalog.GpuLoad, out var gpuLoad) && gpuLoad is not null)
                {
                    subtitle = $"{gpuLoad.Value:0}%";
                    active = gpuLoad.Value >= 85;
                }
                break;

            case "metric.gpu_temp":
                if (sample.Values.TryGetValue(MetricCatalog.GpuTemp, out var gpuTemp) && gpuTemp is not null)
                {
                    subtitle = $"{gpuTemp.Value:0}°C";
                    active = gpuTemp.Value >= 80;
                    if (gpuTemp.Value >= 85) icon = "🔥";
                }
                break;

            case "metric.ram_load":
                if (sample.Values.TryGetValue(MetricCatalog.RamLoad, out var ramLoad) && ramLoad is not null)
                {
                    subtitle = $"{ramLoad.Value:0}%";
                    active = ramLoad.Value >= 85;
                }
                break;

            case "metric.ram_free":
                var totalRam = _metrics?.Info.RamTotalGb ?? 0;
                if (totalRam > 0 && sample.Values.TryGetValue(MetricCatalog.RamUsed, out var ramUsed) && ramUsed is not null)
                {
                    var freeGb = Math.Max(0, totalRam - ramUsed.Value);
                    subtitle = $"{freeGb.ToString("0.0", CultureInfo.InvariantCulture)} ГБ своб.";
                    active = freeGb <= 2.0;
                }
                else if (sample.Values.TryGetValue(MetricCatalog.RamLoad, out var rL) && rL is not null)
                {
                    subtitle = $"{100 - rL.Value:0}% своб.";
                    active = rL.Value >= 85;
                }
                break;

            case "metric.ram_used":
                if (sample.Values.TryGetValue(MetricCatalog.RamUsed, out var usedVal) && usedVal is not null)
                {
                    subtitle = $"{usedVal.Value.ToString("0.0", CultureInfo.InvariantCulture)} ГБ";
                }
                break;

            case "metric.disk_activity":
                if (sample.Values.TryGetValue(MetricCatalog.DiskActivity, out var diskAct) && diskAct is not null)
                {
                    subtitle = $"{diskAct.Value:0}%";
                    active = diskAct.Value >= 85;
                }
                break;

            case "metric.net_down":
                if (sample.Values.TryGetValue(MetricCatalog.NetDown, out var netDown) && netDown is not null)
                {
                    subtitle = FormatBytesSpeed(netDown.Value);
                }
                break;

            case "metric.net_up":
                if (sample.Values.TryGetValue(MetricCatalog.NetUp, out var netUp) && netUp is not null)
                {
                    subtitle = FormatBytesSpeed(netUp.Value);
                }
                break;

            case "metric.sensor":
                parameters.TryGetValue("sensor", out var sensorKey);
                sensorKey ??= MetricCatalog.CpuLoad;
                if (sample.Values.TryGetValue(sensorKey, out var sVal) && sVal is not null)
                {
                    var def = MetricCatalog.Fixed.FirstOrDefault(d => d.Id == sensorKey);
                    var unit = def?.Unit ?? "";
                    subtitle = $"{sVal.Value.ToString("0.#", CultureInfo.InvariantCulture)} {unit}".Trim();
                    if (def?.Max is { } max && max > 0)
                    {
                        active = (sVal.Value / max) >= 0.85;
                    }
                }
                break;
        }
    }

    private static string FormatBytesSpeed(double bytes)
    {
        if (bytes >= 1024 * 1024) return $"{(bytes / (1024 * 1024)).ToString("0.0", CultureInfo.InvariantCulture)} МБ/с";
        if (bytes >= 1024) return $"{(bytes / 1024).ToString("0", CultureInfo.InvariantCulture)} КБ/с";
        return $"{bytes.ToString("0", CultureInfo.InvariantCulture)} Б/с";
    }

    public void Dispose()
    {
        if (_subscribedToMetrics)
        {
            _metrics?.Unsubscribe();
            _subscribedToMetrics = false;
        }
        lock (_sync)
        {
            foreach (var h in _handlers) h.Dispose();
            _handlers.Clear();
        }
    }
}
