using System.Text.Json;
using System.Text.Json.Serialization;
using DeckPanel.Core.Actions;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Models;
using DeckPanel.Core.Monitors;

namespace DeckPanel.Core.Protocol;

/// <summary>
/// Сообщения протокола панель ↔ агент. Все сообщения — JSON-объекты с полем "type".
/// Описание: protocol/PROTOCOL.md в корне репозитория.
/// </summary>
public static class MessageTypes
{
    // панель → агент
    public const string Hello = "hello";
    public const string Pair = "pair";
    public const string Ping = "ping";
    public const string GetSnapshot = "get_snapshot";
    public const string SetPage = "set_page";
    public const string SetProfile = "set_profile";
    public const string CreateProfile = "create_profile";
    public const string RenameProfile = "rename_profile";
    public const string DuplicateProfile = "duplicate_profile";
    public const string DeleteProfile = "delete_profile";
    public const string CreatePage = "create_page";
    public const string RenamePage = "rename_page";
    public const string DeletePage = "delete_page";
    public const string MovePage = "move_page";
    public const string Subscribe = "subscribe";
    public const string Unsubscribe = "unsubscribe";
    public const string SetVolume = "set_volume";
    public const string SetMute = "set_mute";
    public const string SetMix = "set_mix";
    public const string SetLink = "set_link";
    public const string SetMuteAll = "set_mute_all";
    public const string AssignApp = "assign_app";
    public const string SetApp = "set_app";
    public const string SetAppOutput = "set_app_output";
    public const string GetPairInfo = "get_pair_info";
    public const string PairInfo = "pair_info";
    public const string SetDefaultDevice = "set_default_device";
    public const string SetAudienceDevice = "set_audience_device";
    public const string SetDeviceVolume = "set_device_volume";
    public const string SetBrightness = "set_brightness";
    public const string MonitorCursor = "monitor_cursor";
    public const string MonitorLock = "monitor_lock";
    public const string MonitorDim = "monitor_dim";
    public const string MonitorPrimary = "monitor_primary";
    public const string MonitorRelease = "monitor_release";
    public const string SetAppMonitor = "set_app_monitor";
    public const string Tools = "tools";
    public const string Mic = "mic";
    public const string WeatherType = "weather";
    public const string UpdateType = "update";
    public const string UpdateCheck = "update_check";
    public const string UpdateInstall = "update_install";
    public const string MicMetersType = "mic_meters";
    public const string MicConfigSet = "mic_config";
    public const string MicPresetSet = "mic_preset";
    public const string MicEnable = "mic_enable";
    public const string ToolsScript = "tools_script";
    public const string ToolsClicker = "tools_clicker";
    public const string ToolsHotkeys = "tools_hotkeys";
    public const string SetAppMouseLock = "set_app_mouse_lock";
    public const string SetContrast = "set_contrast";
    public const string SetMonitorInput = "set_monitor_input";
    public const string SetDisplayTopology = "set_display_topology";
    public const string SaveDisplayProfile = "save_display_profile";
    public const string ApplyDisplayProfile = "apply_display_profile";
    public const string DeleteDisplayProfile = "delete_display_profile";
    public const string GetMonitors = "get_monitors";
    public const string RunAction = "run_action";
    public const string SetActionSlot = "set_action_slot";
    public const string SetTrackSlot = "set_track_slot";
    public const string GetActionDescriptors = "get_action_descriptors";
    public const string ObsConnect = "obs_connect";

    // агент → панель
    public const string Welcome = "welcome";
    public const string Paired = "paired";
    public const string Pong = "pong";
    public const string Snapshot = "snapshot";
    public const string State = "state";
    public const string MetricsInfo = "metrics_info";
    public const string Metrics = "metrics";
    public const string Mixer = "mixer";
    public const string Vu = "vu";
    public const string Monitors = "monitors";
    public const string ActionDescriptors = "action_descriptors";
    public const string ActionsState = "actions_state";
    public const string ActionResult = "action_result";
    public const string Error = "error";
}

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string Serialize<T>(T message) => JsonSerializer.Serialize(message, Options);
}

public sealed record AgentInfo(string Name, string Version, int Port);

/// <summary>Ответ на hello. Если paired = false, панели нужно пройти pair.</summary>
public sealed record WelcomeMessage(AgentInfo Agent, bool Paired, string? DeviceId)
{
    public string Type => MessageTypes.Welcome;
}

public sealed record PairedMessage(string Token, string DeviceId)
{
    public string Type => MessageTypes.Paired;
}

/// <summary>PIN и адреса для подключения ещё одного устройства. ExpiresAt в миллисекундах Unix.</summary>
public sealed record PairInfoMessage(string Pin, long ExpiresAt, IReadOnlyList<string> Addresses)
{
    public string Type => MessageTypes.PairInfo;
}

public sealed record PongMessage(long T)
{
    public string Type => MessageTypes.Pong;
}

public sealed record SnapshotMessage(
    AgentInfo Agent,
    IReadOnlyList<Profile> Profiles,
    IReadOnlyList<ChannelInfo> Channels,
    string ActiveProfileId,
    string ActivePageId)
{
    public string Type => MessageTypes.Snapshot;
}

public sealed record StateMessage(string ActiveProfileId, string ActivePageId)
{
    public string Type => MessageTypes.State;
}

public sealed record ErrorMessage(string Code, string Message, string? ReplyTo = null)
{
    public string Type => MessageTypes.Error;
}

/// <summary>Имена потоков для subscribe и unsubscribe.</summary>
public static class Streams
{
    public const string Metrics = "metrics";
    public const string Vu = "vu";
    /// <summary>Озвучка и предупреждения для планшета: сообщения speech и alert приходят только подписавшимся.</summary>
    public const string Speech = "speech";
}

/// <summary>Голосовая реплика Ирины: планшет скачивает WAV по Url и проигрывает.</summary>
public sealed record SpeechMessage(string Id, string Text, string Url)
{
    public string Type => "speech";
}

/// <summary>Состояние голосового помощника и журнал общения. ageSeconds — сколько секунд назад помощник выходил на связь (на момент отправки).</summary>
public sealed record AssistantMessage(int AgeSeconds, bool EverSeen, IReadOnlyDictionary<string, string> Info, IReadOnlyList<DeckPanel.Core.Assistant.AssistantEntry> Entries)
{
    public string Type => "assistant";
    public static AssistantMessage From(DeckPanel.Core.Assistant.AssistantState s) => new(s.AgeSeconds == int.MaxValue ? -1 : s.AgeSeconds, s.EverSeen, s.Info, s.Entries);
}

/// <summary>Предупреждения подтверждены: планшеты убирают знак и баннеры.</summary>
public sealed record AlertAckMessage
{
    public string Type => "alert_ack";
}

public sealed record ScheduleItem(string Id, string Title, string Kind, string Time, string? Date, string Repeat, int Days, string? Command, bool Enabled);
public sealed record UpcomingItem(string Id, string Title, string Kind, long At);

/// <summary>Задачи планировщика и ближайшие срабатывания. serverNow нужен, чтобы планшет с неточными часами показывал верное время.</summary>
public sealed record ScheduleMessage(IReadOnlyList<ScheduleItem> Tasks, IReadOnlyList<UpcomingItem> Upcoming, long ServerNow)
{
    public string Type => "schedule";
}

/// <summary>Будильник звонит: планшет играет сигнал и показывает «Стоп» и «Отложить».</summary>
public sealed record AlarmMessage(string Id, string Title)
{
    public string Type => "alarm";
}

public sealed record AlarmStopMessage(string Id)
{
    public string Type => "alarm_stop";
}

public sealed record AlertMessage(string Id, string Level, string Title, string Text, long At)
{
    public string Type => "alert";
    public static AlertMessage From(DeckPanel.Core.Alerts.AlertItem a) => new(a.Id, a.Level, a.Title, a.Text, a.At);
}

/// <summary>Сведения об оборудовании и каталог метрик. Шлётся при подписке на поток metrics.</summary>
public sealed record MetricsInfoMessage(HardwareInfo Hardware, IReadOnlyList<MetricDef> Catalog, IReadOnlyList<string> Warnings)
{
    public string Type => MessageTypes.MetricsInfo;
}

/// <summary>Замер метрик. Значение null или отсутствие ключа означает, что датчик недоступен.</summary>
public sealed record MetricsMessage(long T, IReadOnlyDictionary<string, double?> V, IReadOnlyList<double> Cores)
{
    public string Type => MessageTypes.Metrics;
}

/// <summary>Состояние микшера. Рассылается всем авторизованным панелям при каждом изменении.</summary>
public sealed record MixerMessage(
    string ActiveMix,
    bool Link,
    bool MuteAll,
    string? Device,
    IReadOnlyList<ChannelState> Channels,
    IReadOnlyList<AppState> Apps,
    IReadOnlyList<AudioDeviceDef>? Devices = null,
    string? AudienceDeviceId = null,
    AudienceStatus? Audience = null,
    bool CanRouteApps = false)
{
    public string Type => MessageTypes.Mixer;

    public static MixerMessage From(MixerState s) => new(
        s.ActiveMix, s.Link, s.MuteAll, s.Device, s.Channels, s.Apps, s.Devices, s.AudienceDeviceId, s.Audience, s.CanRouteApps);
}

/// <summary>Уровни сигнала по каналам, 0..100. Шлётся 25 раз в секунду подписанным на поток vu.</summary>
public sealed record VuMessage(long T, IReadOnlyDictionary<string, int> Levels)
{
    public string Type => MessageTypes.Vu;
}

/// <summary>Состояние мониторов и профилей дисплеев. Рассылается при подключении и при любых изменениях.</summary>
public sealed record MonitorsMessage(
    IReadOnlyList<DisplayMonitor> Monitors,
    IReadOnlyList<DisplayProfile> Profiles,
    string? ActiveProfileId,
    string? CurrentTopology,
    MonitorsNotice? Notice = null,
    IReadOnlyDictionary<string, string>? AppMonitors = null,
    IReadOnlyList<string>? AppMouseLock = null,
    IReadOnlyList<DeckPanel.Core.Monitors.ImagePreset>? ImagePresets = null,
    bool LinkBrightness = false)
{
    public string Type => MessageTypes.Monitors;

    public static MonitorsMessage From(MonitorsState s) => new(s.Monitors, s.Profiles, s.ActiveProfileId, s.CurrentTopology, s.Notice, s.AppMonitors, s.AppMouseLock, s.ImagePresets, s.LinkBrightness);
}

/// <summary>Обработка микрофона: настройки, состояние движка и уровни.</summary>
public sealed record MicMessage(DeckPanel.Core.Mic.MicConfig Config, DeckPanel.Core.Mic.MicStatus Status, DeckPanel.Core.Mic.MicMeters Meters, IReadOnlyList<DeckPanel.Core.Mic.MicInput>? Inputs = null)
{
    public string Type => MessageTypes.Mic;

    public static MicMessage From(DeckPanel.Core.Mic.MicState s) => new(s.Config, s.Status, s.Meters, s.Inputs);
}

/// <summary>Состояние автообновления: текущая и доступная версии, статус, описание релиза.</summary>
public sealed record UpdateMessage(string Current, string? Latest, bool Available, string Status, string? Notes, bool Busy)
{
    public string Type => MessageTypes.UpdateType;

    public static UpdateMessage From(DeckPanel.Core.Updates.UpdateState s) => new(s.Current, s.Latest, s.Available, s.Status, s.Notes, s.Busy);
}

/// <summary>Погода: температура, описание, ветер.</summary>
public sealed record WeatherMessage(string City, double Temperature, int Code, string Condition, double WindSpeed,
    double? FeelsLike = null, double? Humidity = null, double? Precipitation = null, DateTimeOffset? UpdatedAt = null,
    string Source = "Open-Meteo", string SourceUrl = "https://open-meteo.com/", DateTimeOffset? ForecastAt = null, double? PressureMmHg = null)
{
    public string Type => MessageTypes.WeatherType;

    public static WeatherMessage From(DeckPanel.Core.Weather.WeatherInfo w) => new(w.City, w.Temperature, w.Code, w.Condition, w.WindSpeed, w.FeelsLike, w.Humidity, w.Precipitation, w.UpdatedAt, w.Source, w.SourceUrl, w.ForecastAt, w.PressureMmHg);
}

/// <summary>Уровни микрофона для индикаторов (дБ). Рассылаются, пока обработка работает.</summary>
public sealed record MicMetersMessage(double InputDb, double OutputDb, double ReductionDb, bool GateOpen)
{
    public string Type => MessageTypes.MicMetersType;
}

/// <summary>Скрипты, автокликер и горячие клавиши. Рассылается при подключении и при любых изменениях.</summary>
public sealed record ToolsMessage(
    IReadOnlyList<DeckPanel.Core.Tools.ScriptState> Scripts,
    IReadOnlyList<DeckPanel.Core.Tools.DetectedScript> Detected,
    DeckPanel.Core.Tools.AutoClickerState AutoClicker,
    IReadOnlyList<DeckPanel.Core.Tools.HotkeyState> Hotkeys,
    bool ScriptEngineAvailable,
    string? Notice = null)
{
    public string Type => MessageTypes.Tools;

    public static ToolsMessage From(DeckPanel.Core.Tools.ToolsState s) => new(s.Scripts, s.Detected, s.AutoClicker, s.Hotkeys, s.ScriptEngineAvailable, s.Notice);
}

/// <summary>Каталог доступных действий и их параметров. Шлётся при подключении или по запросу.</summary>
public sealed record ActionDescriptorsMessage(IReadOnlyList<ActionDescriptor> Descriptors)
{
    public string Type => MessageTypes.ActionDescriptors;
}

/// <summary>Динамическое состояние слотов действий, медиаплеера, OBS и Discord. Рассылается при изменениях.</summary>
public sealed record ActionsStateMessage(
    MediaState? Media,
    ObsState? Obs,
    IReadOnlyDictionary<int, ActionSlotState> Slots,
    DiscordState? Discord = null)
{
    public string Type => MessageTypes.ActionsState;
}

/// <summary>Результат выполнения действия (в ответ на run_action с полем id).</summary>
public sealed record ActionResultMessage(bool Success, string? Error, string? ReplyTo)
{
    public string Type => MessageTypes.ActionResult;
}


