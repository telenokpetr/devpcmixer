using DeckPanel.Core.Actions;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Models;
using DeckPanel.Core.State;

namespace DeckPanel.Core.Voice;

public sealed record VoiceResult(bool Success, string Reply);

/// <summary>Выполняет голосовые команды над микшером, страницами и действиями. Ответ короткий, чтобы помощник мог его произнести.</summary>
public sealed class VoiceExecutor
{
    private readonly AgentState _state;
    private readonly MixerService _mixer;
    private readonly ActionsService _actions;
    private readonly DeckPanel.Core.Metrics.MetricsService? _metrics;
    private readonly DeckPanel.Core.Weather.WeatherService? _weather;
    private readonly DeckPanel.Core.Alerts.AlertService? _alerts;
    private readonly DeckPanel.Core.Schedule.ScheduleService? _schedule;
    private readonly Func<DateTime> _now;
    private readonly DeckPanel.Core.Monitors.MonitorsService? _monitors;

    public VoiceExecutor(AgentState state, MixerService mixer, ActionsService actions,
        DeckPanel.Core.Metrics.MetricsService? metrics = null, DeckPanel.Core.Weather.WeatherService? weather = null,
        DeckPanel.Core.Alerts.AlertService? alerts = null, DeckPanel.Core.Schedule.ScheduleService? schedule = null, Func<DateTime>? now = null, DeckPanel.Core.Monitors.MonitorsService? monitors = null)
    {
        _monitors = monitors;
        _alerts = alerts;
        _schedule = schedule;
        _now = now ?? (() => DateTime.Now);
        _state = state;
        _mixer = mixer;
        _actions = actions;
        _metrics = metrics;
        _weather = weather;
    }

    public async Task<VoiceResult> ExecuteAsync(string? phrase, CancellationToken ct = default)
    {
        var intent = VoiceCommands.Parse(phrase);
        switch (intent.Kind)
        {
            case VoiceIntentKind.None:
                return new VoiceResult(false, "Не понял команду");

            case VoiceIntentKind.SetVolume:
                return SetVolume(intent.Channel, intent.Value);

            case VoiceIntentKind.Louder or VoiceIntentKind.Quieter:
            {
                var delta = intent.Kind == VoiceIntentKind.Louder ? intent.Value : -intent.Value;
                var current = CurrentVolume(intent.Channel);
                if (current is null) return new VoiceResult(false, "Не нашёл этот канал");
                return SetVolume(intent.Channel, (int)Math.Clamp(current.Value + delta, 0, 100));
            }

            case VoiceIntentKind.Mute or VoiceIntentKind.Unmute:
            {
                var muted = intent.Kind == VoiceIntentKind.Mute;
                if (intent.Channel is null)
                {
                    var device = _mixer.GetState().Devices?.FirstOrDefault(d => d.Flow == "render" && d.IsDefault);
                    if (device is null) return new VoiceResult(false, "Не нашёл основное устройство вывода");
                    _mixer.SetDeviceVolume(device.Id, null, muted);
                    return new VoiceResult(true, muted ? "Звук выключен" : "Звук включён");
                }
                if (!ChannelExists(intent.Channel)) return new VoiceResult(false, "Не нашёл этот канал");
                _mixer.SetMute(intent.Channel, ActiveMix(), muted);
                return new VoiceResult(true, $"{(muted ? "Выключил" : "Включил")} звук {VoiceCommands.ChannelTitle(intent.Channel)}");
            }

            case VoiceIntentKind.MuteAll or VoiceIntentKind.UnmuteAll:
            {
                var mute = intent.Kind == VoiceIntentKind.MuteAll;
                _mixer.SetMuteAll(mute);
                return new VoiceResult(true, mute ? "Весь звук выключен" : "Весь звук включён");
            }

            case VoiceIntentKind.Mix:
                _mixer.SetMix(intent.Text!);
                return new VoiceResult(true, intent.Text == "audience" ? "Микс зрителей" : "Ваш микс");

            case VoiceIntentKind.Page:
                return SwitchPage(intent.Value);

            case VoiceIntentKind.Profile:
                return SwitchProfile(intent.Value);

            case VoiceIntentKind.Topology:
                return await Action("monitor.topology", $"Режим экранов изменён", ct, ("mode", intent.Text!));

            case VoiceIntentKind.LockMouse:
                return await Action("monitor.lock_active", "Мышь заперта", ct);

            case VoiceIntentKind.UnlockMouse:
                return await Action("monitor.release", "Замок снят", ct);

            case VoiceIntentKind.BlackScreen:
                return await Action("monitor.blank_toggle", "Готово", ct, ("monitor", (intent.Value > 0 ? intent.Value : 2).ToString()));

            case VoiceIntentKind.Release:
                return await Action("monitor.release", "Экраны возвращены", ct);

            case VoiceIntentKind.NextDisplay:
                return await Action("monitor.cursor_next", "Курсор перенесён", ct);

            // Пауза и «продолжить» переключают один и тот же ключ, поэтому смотрим на состояние плеера: «пауза» на уже стоящем плеере ничего не нажимает
            case VoiceIntentKind.MediaPause:
                return _actions.Media is { IsPlaying: false }
                    ? new VoiceResult(true, "Уже на паузе")
                    : await Action("media.play_pause", "Пауза", ct);

            case VoiceIntentKind.MediaPlay:
                return _actions.Media is { IsPlaying: true }
                    ? new VoiceResult(true, "Уже играет")
                    : await Action("media.play_pause", "Продолжаю", ct);

            case VoiceIntentKind.MediaNext:
                return await Action("media.next", "Следующий трек", ct);

            case VoiceIntentKind.MediaPrev:
                return await Action("media.prev", "Предыдущий трек", ct);

            case VoiceIntentKind.PrimaryMonitor:
            {
                if (_monitors is null || intent.Value <= 0) return await Action("monitor.primary_next", "Основной монитор сменён", ct);
                var list = _monitors.GetState().Monitors.Where(m => m.Width > 0).ToList();
                return intent.Value <= list.Count && _monitors.SetPrimary(list[intent.Value - 1].Id)
                    ? new VoiceResult(true, $"Основным станет монитор {intent.Value}")
                    : new VoiceResult(false, "Нет монитора с таким номером");
            }

            case VoiceIntentKind.IdentifyMonitors:
            {
                if (_monitors is null) return new VoiceResult(false, "Мониторы недоступны");
                var count = _monitors.IdentifyMonitors();
                return count == 0 ? new VoiceResult(false, "Мониторы не найдены") : new VoiceResult(true, $"Показываю номера: {count} {Plural(count, "монитор", "монитора", "мониторов")}");
            }

            case VoiceIntentKind.MatchBrightness:
            {
                if (_monitors is null) return new VoiceResult(false, "Мониторы недоступны");
                var level = _monitors.MatchBrightness();
                return level is null ? new VoiceResult(false, "Нет мониторов с регулировкой яркости") : new VoiceResult(true, $"Яркость выровнена: {level} {Plural(level.Value, "процент", "процента", "процентов")}");
            }

            case VoiceIntentKind.Brightness:
            {
                if (_monitors is null) return new VoiceResult(false, "Мониторы недоступны");
                var n = _monitors.SetImage(DeckPanel.Core.Monitors.MonitorCapabilities.Brightness, intent.Value, intent.Text ?? "all");
                return n == 0 ? new VoiceResult(false, "Монитор не поддерживает регулировку яркости") : new VoiceResult(true, $"Яркость {intent.Value} {Plural(intent.Value, "процент", "процента", "процентов")}");
            }

            case VoiceIntentKind.BrightnessStep:
            {
                if (_monitors is null) return new VoiceResult(false, "Мониторы недоступны");
                var level = _monitors.AdjustBrightness(intent.Value, intent.Text ?? "all");
                return level is null ? new VoiceResult(false, "Монитор не поддерживает регулировку яркости") : new VoiceResult(true, $"Яркость {level} {Plural(level.Value, "процент", "процента", "процентов")}");
            }

            case VoiceIntentKind.Contrast:
            {
                if (_monitors is null) return new VoiceResult(false, "Мониторы недоступны");
                var n = _monitors.SetImage(DeckPanel.Core.Monitors.MonitorCapabilities.Contrast, intent.Value, intent.Text ?? "all");
                return n == 0 ? new VoiceResult(false, "Монитор не поддерживает регулировку контраста") : new VoiceResult(true, $"Контраст {intent.Value}");
            }

            case VoiceIntentKind.MonitorInput:
            {
                if (_monitors is null) return new VoiceResult(false, "Мониторы недоступны");
                var keyword = intent.Text switch { "hdmi" => "HDMI", "displayport" => "DisplayPort", "dvi" => "DVI", "vga" => "VGA", _ => "USB" };
                var switched = 0;
                string? title = null;
                foreach (var m in _monitors.GetState().Monitors.Where(m => m.SupportedCapabilities.Contains(DeckPanel.Core.Monitors.MonitorCapabilities.Input)))
                {
                    var matches = m.Inputs.Where(i => i.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToList();
                    var chosen = (intent.Value > 0 ? matches.FirstOrDefault(i => i.Name.Contains(intent.Value.ToString())) : null) ?? matches.FirstOrDefault();
                    if (chosen is null || !_monitors.SetInput(m.Id, chosen.Code)) continue;
                    switched++; title ??= chosen.Name;
                }
                return switched == 0 ? new VoiceResult(false, "Не нашёл такой вход") : new VoiceResult(true, $"Вход {title}");
            }

            case VoiceIntentKind.ImagePreset:
            {
                if (_monitors is null) return new VoiceResult(false, "Мониторы недоступны");
                var applied = _monitors.ApplyImagePreset(intent.Text ?? "");
                return applied is null ? new VoiceResult(false, "Нет такого режима изображения") : new VoiceResult(true, $"Режим {applied}");
            }

            case VoiceIntentKind.ScheduleAdd:
            {
                if (_schedule is null) return new VoiceResult(false, "Планировщик недоступен");
                var now = _now();
                var parsed = DeckPanel.Core.Schedule.ScheduleVoice.Parse(intent.Text ?? "", now);
                if (parsed is null) return new VoiceResult(false, "Не понял время. Скажите, например: будильник на семь тридцать");
                _schedule.Upsert(new DeckPanel.Core.Schedule.ScheduleTask
                {
                    Kind = parsed.Kind, Time = parsed.Time, Date = parsed.Date, Repeat = parsed.Repeat, Title = parsed.Title,
                });
                return new VoiceResult(true, DeckPanel.Core.Schedule.ScheduleVoice.Spoken(parsed, now));
            }

            case VoiceIntentKind.ScheduleList:
            {
                if (_schedule is null) return new VoiceResult(false, "Планировщик недоступен");
                var next = _schedule.Upcoming(_now(), 3);
                if (next.Count == 0) return new VoiceResult(true, "Ничего не запланировано");
                var parts = next.Select(n => $"{(n.At.Date == _now().Date ? "сегодня" : n.At.Date == _now().Date.AddDays(1) ? "завтра" : n.At.ToString("dd.MM"))} в {n.At:HH:mm} {(n.Task.Kind == DeckPanel.Core.Schedule.TaskKinds.Alarm ? "будильник" : n.Task.Title)}");
                return new VoiceResult(true, "Ближайшее: " + string.Join("; ", parts));
            }

            case VoiceIntentKind.ScheduleClear:
            {
                if (_schedule is null) return new VoiceResult(false, "Планировщик недоступен");
                var kind = intent.Text == "alarm" ? DeckPanel.Core.Schedule.TaskKinds.Alarm : DeckPanel.Core.Schedule.TaskKinds.Reminder;
                var removed = _schedule.DeleteKind(kind);
                return new VoiceResult(true, removed == 0 ? "Таких задач нет" : kind == DeckPanel.Core.Schedule.TaskKinds.Alarm ? "Будильники удалены" : "Напоминания удалены");
            }

            case VoiceIntentKind.AlarmStop:
                if (_schedule is null) return new VoiceResult(false, "Планировщик недоступен");
                return _schedule.StopAlarm() ? new VoiceResult(true, "Будильник выключен") : new VoiceResult(false, "Сейчас ничего не звонит");

            case VoiceIntentKind.AlarmSnooze:
            {
                if (_schedule?.ActiveAlarm is not { } ringing) return new VoiceResult(false, "Сейчас ничего не звонит");
                _schedule.Snooze(ringing.Id, DateTimeOffset.UtcNow);
                _schedule.StopAlarm();
                return new VoiceResult(true, "Отложил на девять минут");
            }

            case VoiceIntentKind.AlertAck:
            {
                if (_alerts is null) return new VoiceResult(false, "Уведомления недоступны");
                var waiting = _alerts.Pending;
                _alerts.Acknowledge();
                return new VoiceResult(true, waiting > 0 ? "Уведомление отключено" : "Активных уведомлений нет");
            }

            case VoiceIntentKind.Weather:
                return WeatherReply();

            case VoiceIntentKind.Status:
                return await StatusReply(intent.Text!, ct);

            case VoiceIntentKind.ObsStream:
            {
                var obs = _actions.Obs;
                if (obs is not { Connected: true }) return new VoiceResult(false, "OBS не подключён");
                var want = intent.Value == 1;
                if (obs.Streaming == want) return new VoiceResult(true, want ? "Трансляция уже идёт" : "Трансляция уже остановлена");
                return await Action("obs.stream_toggle", want ? "Запускаю трансляцию" : "Останавливаю трансляцию", ct);
            }

            case VoiceIntentKind.ObsRecord:
            {
                var obs = _actions.Obs;
                if (obs is not { Connected: true }) return new VoiceResult(false, "OBS не подключён");
                var want = intent.Value == 1;
                if (obs.Recording == want) return new VoiceResult(true, want ? "Запись уже идёт" : "Запись уже остановлена");
                return await Action("obs.record_toggle", want ? "Начинаю запись" : "Останавливаю запись", ct);
            }

            case VoiceIntentKind.ObsScene:
            {
                var obs = _actions.Obs;
                if (obs is not { Connected: true }) return new VoiceResult(false, "OBS не подключён");
                var wanted = intent.Text!.Replace('ё', 'е');
                var scene = obs.Scenes.FirstOrDefault(s => s.Replace('ё', 'е').Equals(wanted, StringComparison.OrdinalIgnoreCase))
                    ?? obs.Scenes.FirstOrDefault(s => s.Replace('ё', 'е').Contains(wanted, StringComparison.OrdinalIgnoreCase) || wanted.Contains(s.Replace('ё', 'е'), StringComparison.OrdinalIgnoreCase));
                return scene is null ? new VoiceResult(false, "Не нашёл такую сцену") : await Action("obs.scene", $"Сцена {scene}", ct, ("scene", scene));
            }

            case VoiceIntentKind.MicPreset:
                return await Action("micfx.preset", $"Микрофон: {DeckPanel.Core.Mic.MicPresets.Title(intent.Text!).ToLowerInvariant()}", ct, ("preset", intent.Text!));
        }
        return new VoiceResult(false, "Не понял команду");
    }

    /// <summary>Число с существительным в нужной форме: 1 градус, 2 градуса, 5 градусов.</summary>
    public static string Plural(long n, string one, string few, string many)
    {
        var a = Math.Abs(n) % 100;
        var b = a % 10;
        return a is > 10 and < 20 ? many : b == 1 ? one : b is >= 2 and <= 4 ? few : many;
    }

    public static string SignedDegrees(double value)
    {
        var n = (int)Math.Round(value);
        var sign = n > 0 ? "плюс " : n < 0 ? "минус " : "";
        return $"{sign}{Math.Abs(n)}";
    }

    private VoiceResult WeatherReply()
    {
        var w = _weather?.Current;
        if (w is null) return new VoiceResult(false, "Погода пока не загружена");
        var condition = DeckPanel.Core.Weather.WeatherCodes.Describe(w.Code) switch
        {
            "CLEAR" => "ясно", "MOSTLY CLEAR" => "малооблачно", "CLOUDY" => "облачно", "OVERCAST" => "пасмурно", "FOG" => "туман",
            "DRIZZLE" => "морось", "RAIN" => "дождь", "SHOWERS" => "ливень", "SNOW" => "снег", "STORM" => "гроза", _ => "",
        };
        var parts = new List<string> { $"{w.City} сейчас {SignedDegrees(w.Temperature)} {Plural((long)Math.Round(Math.Abs(w.Temperature)), "градус", "градуса", "градусов")}" };
        if (condition.Length > 0) parts.Add(condition);
        if (w.WindSpeed >= 0.5) parts.Add($"ветер {Math.Round(w.WindSpeed)} {Plural((long)Math.Round(w.WindSpeed), "метр", "метра", "метров")} в секунду");
        if (w.FeelsLike is { } feels && Math.Abs(feels - w.Temperature) >= 2) parts.Add($"ощущается как {SignedDegrees(feels)}");
        return new VoiceResult(true, string.Join(", ", parts));
    }

    private async Task<VoiceResult> StatusReply(string what, CancellationToken ct)
    {
        if (_metrics is null) return new VoiceResult(false, "Показатели недоступны");
        DeckPanel.Core.Metrics.MetricsSample? sample;
        _metrics.Subscribe();
        try { sample = _metrics.Last ?? await _metrics.WaitForSampleAsync(TimeSpan.FromSeconds(3), ct); }
        finally { _metrics.Unsubscribe(); }
        double? Get(string key) => sample is not null && sample.Values.TryGetValue(key, out var v) ? v : null;
        string Percent(double v) => $"{Math.Round(v)} {Plural((long)Math.Round(v), "процент", "процента", "процентов")}";
        switch (what)
        {
            case "cpu_temp" when Get(DeckPanel.Core.Metrics.MetricCatalog.CpuTemp) is { } t:
                return new VoiceResult(true, $"Процессор {Math.Round(t)} {Plural((long)Math.Round(t), "градус", "градуса", "градусов")}");
            case "gpu_temp" when Get(DeckPanel.Core.Metrics.MetricCatalog.GpuTemp) is { } t:
                return new VoiceResult(true, $"Видеокарта {Math.Round(t)} {Plural((long)Math.Round(t), "градус", "градуса", "градусов")}");
            case "cpu_load" when Get(DeckPanel.Core.Metrics.MetricCatalog.CpuLoad) is { } l:
                return new VoiceResult(true, $"Процессор загружен на {Percent(l)}");
            case "gpu_load" when Get(DeckPanel.Core.Metrics.MetricCatalog.GpuLoad) is { } l:
                return new VoiceResult(true, $"Видеокарта загружена на {Percent(l)}");
            case "ram" when Get(DeckPanel.Core.Metrics.MetricCatalog.RamLoad) is { } l:
            {
                var used = Get(DeckPanel.Core.Metrics.MetricCatalog.RamUsed);
                return new VoiceResult(true, used is { } u ? $"Занято {Percent(l)} памяти, {Math.Round(u, 1)} гигабайта" : $"Занято {Percent(l)} памяти");
            }
            case "net" when Get(DeckPanel.Core.Metrics.MetricCatalog.NetDown) is { } down:
            {
                var up = Get(DeckPanel.Core.Metrics.MetricCatalog.NetUp) ?? 0;
                return new VoiceResult(true, $"Скачивание {Math.Round(down / 1048576, 1)} мегабайта в секунду, отдача {Math.Round(up / 1048576, 1)}");
            }
            case "disk" when Get(DeckPanel.Core.Metrics.MetricCatalog.DiskUsedPrefix + "C") is { } d:
                return new VoiceResult(true, $"Диск C занят на {Percent(d)}");
        }
        return new VoiceResult(false, "Нет данных по этому показателю");
    }

    private VoiceResult SetVolume(string? channel, int value)
    {
        if (channel is null)
        {
            var device = _mixer.GetState().Devices?.FirstOrDefault(d => d.Flow == "render" && d.IsDefault);
            if (device is null) return new VoiceResult(false, "Не нашёл основное устройство вывода");
            _mixer.SetDeviceVolume(device.Id, value / 100f, false);
            return new VoiceResult(true, $"Громкость {value} процентов");
        }
        if (!ChannelExists(channel)) return new VoiceResult(false, "Не нашёл этот канал");
        _mixer.SetVolume(channel, ActiveMix(), value);
        return new VoiceResult(true, $"Громкость {VoiceCommands.ChannelTitle(channel)} {value} процентов");
    }

    private double? CurrentVolume(string? channel)
    {
        var s = _mixer.GetState();
        if (channel is null)
            return s.Devices?.FirstOrDefault(d => d.Flow == "render" && d.IsDefault) is { } d ? Math.Round(d.Volume * 100) : null;
        var ch = s.Channels.FirstOrDefault(c => c.Id == channel);
        return ch is null ? null : (ActiveMix() == MixNames.Audience ? ch.Audience : ch.Creator);
    }

    private bool ChannelExists(string channel) => _mixer.GetState().Channels.Any(c => c.Id == channel);

    private string ActiveMix() => _mixer.GetState().ActiveMix;

    private VoiceResult SwitchPage(int direction)
    {
        var profile = _state.ActiveProfile;
        if (profile.Pages.Count <= 1) return new VoiceResult(false, "Страница одна");
        var index = profile.Pages.FindIndex(p => p.Id == profile.ActivePageId);
        var next = profile.Pages[(Math.Max(index, 0) + direction + profile.Pages.Count) % profile.Pages.Count];
        _state.SetPage(next.Id);
        return new VoiceResult(true, $"Страница {next.Name}");
    }

    private VoiceResult SwitchProfile(int direction)
    {
        var profiles = _state.Snapshot().Profiles;
        if (profiles.Count <= 1) return new VoiceResult(false, "Профиль один");
        var activeId = _state.ActiveProfile.Id;
        var index = profiles.ToList().FindIndex(p => p.Id == activeId);
        var next = profiles[(Math.Max(index, 0) + direction + profiles.Count) % profiles.Count];
        _state.SetProfile(next.Id);
        return new VoiceResult(true, $"Профиль {next.Name}");
    }

    private async Task<VoiceResult> Action(string type, string reply, CancellationToken ct, params (string Key, string Value)[] parameters)
    {
        var dict = parameters.ToDictionary(p => p.Key, p => p.Value);
        var result = await _actions.ExecuteActionAsync(type, dict, ct);
        return result.Success ? new VoiceResult(true, reply) : new VoiceResult(false, result.Error ?? "Не получилось");
    }
}
