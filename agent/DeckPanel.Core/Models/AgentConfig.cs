namespace DeckPanel.Core.Models;

/// <summary>Корневой конфиг агента. Хранится в %AppData%\DeckPanel\config.json.</summary>
public sealed class AgentConfig
{
    public int Version { get; set; } = 1;
    public string AgentName { get; set; } = Environment.MachineName;

    /// <summary>Подробность журнала в файле: Debug, Information, Warning, Error. Журнал лежит в папке logs рядом с конфигом.</summary>
    public string LogLevel { get; set; } = "Information";
    public int Port { get; set; } = 4780;
    public int DiscoveryPort { get; set; } = 4781;
    public string ActiveProfileId { get; set; } = "";
    public List<Profile> Profiles { get; set; } = new();
    public List<PairedDevice> PairedDevices { get; set; } = new();
    public MixerConfig Mixer { get; set; } = new();
    public MonitorsConfig Monitors { get; set; } = new();
    public HardwareConfig Hardware { get; set; } = new();
    public Security.SecurityConfig Security { get; set; } = new();
    public Tools.ToolsConfig Tools { get; set; } = new();
    public WidgetConfig Widget { get; set; } = new();
    public ScreensaverConfig Screensaver { get; set; } = new();
    public AlertsConfig Alerts { get; set; } = new();
    /// <summary>Задачи планировщика: будильники, напоминания и команды по расписанию.</summary>
    public List<DeckPanel.Core.Schedule.ScheduleTask> Schedule { get; set; } = new();
    /// <summary>Общий вид часов и темы; null, пока его не выбрали: тогда каждое устройство использует свой.</summary>
    public AppearanceConfig? Appearance { get; set; }
    public Network.InternetConfig Internet { get; set; } = new();
    public Mic.MicConfig Mic { get; set; } = new();
    public Weather.WeatherConfig Weather { get; set; } = new();
    public Updates.UpdateConfig Update { get; set; } = new();
}

/// <summary>Мини-микшер на рабочем столе ПК: показан ли он и где стоит.</summary>
public sealed class WidgetConfig
{
    public bool Visible { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
}

/// <summary>Настройки аппаратного моста (контроллеры ESP32 / Arduino через USB-Serial COM-порт).</summary>
public sealed class HardwareConfig
{
    /// <summary>Выключен по умолчанию: открытие чужих COM-портов может сбросить устройство или инициировать Bluetooth-соединение.</summary>
    public bool Enabled { get; set; }

    /// <summary>Имя порта (COM5) или "auto": тогда пробуются только USB-порты.</summary>
    public string PortName { get; set; } = "auto";
    public int BaudRate { get; set; } = 115200;
    public double VolumeStep { get; set; } = 2.0;

    /// <summary>Микрофон на консоли ESP32-S3 (I2S): звук идёт на виртуальный кабель для голосового помощника.</summary>
    public Hardware.HardwareMicConfig Mic { get; set; } = new();
}

/// <summary>Настройки мониторов и сохранённые профили дисплеев.</summary>
public sealed class MonitorsConfig
{
    public string? ActiveProfileId { get; set; }
    public List<DisplayProfileConfig> Profiles { get; set; } = new();

    /// <summary>Монитор для приложения: окна приложения переносятся на него. Ключ: имя процесса без .exe в нижнем регистре.</summary>
    public Dictionary<string, string> AppMonitors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Приложения, для которых мышь запирается на их мониторе, пока они активны (на переднем плане).</summary>
    public List<string> AppMouseLock { get; set; } = new();

    /// <summary>Связать яркость: изменение на одном мониторе применяется ко всем, которые её поддерживают.</summary>
    public bool LinkBrightness { get; set; }

    /// <summary>Пресеты изображения: яркость, контраст и вход каждого монитора («день», «ночь», «кино»).</summary>
    public List<ImagePresetConfig> ImagePresets { get; set; } = new();
}

public sealed class ImagePresetConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Пресет";
    /// <summary>Настройки по идентификатору монитора.</summary>
    public Dictionary<string, MonitorImageConfig> Monitors { get; set; } = new();
}

public sealed class MonitorImageConfig
{
    public int? Brightness { get; set; }
    public int? Contrast { get; set; }
    public int? Input { get; set; }
}

public sealed class DisplayProfileConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Профиль";
    public string? Topology { get; set; }
    public string? EncodedConfig { get; set; }
}

/// <summary>Настройки микшера: активный микс, режимы, уровни каналов и привязка приложений к каналам.</summary>
public sealed class MixerConfig
{
    public string ActiveMix { get; set; } = "creator";
    public bool Link { get; set; }
    public bool MuteAll { get; set; }

    /// <summary>Канал для приложений без правила. Приложения, которых нет в Rules, попадают сюда.</summary>
    public string FallbackChannel { get; set; } = Models.Channels.Game;

    /// <summary>Идентификатор устройства вывода для Audience (микс зрителей в OBS) или null.</summary>
    public string? AudienceDeviceId { get; set; }

    public Dictionary<string, ChannelLevel> Channels { get; set; } = new();

    /// <summary>Громкость и mute отдельных приложений. Имеют приоритет над фейдером канала. Ключ: имя процесса без .exe в нижнем регистре.</summary>
    /// <summary>Устройство вывода для приложения (идентификатор устройства Windows). Ключ: имя процесса без .exe в нижнем регистре.</summary>
    public Dictionary<string, string> AppOutputs { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, AppOverride> AppOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Имя процесса в нижнем регистре без .exe → идентификатор канала.</summary>
    public Dictionary<string, string> Rules { get; set; } = DefaultRules();

    public static Dictionary<string, string> DefaultRules()
    {
        var rules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in new[] { "discord", "discordptb", "discordcanary", "telegram", "teams", "ms-teams", "zoom", "skype", "slack", "viber", "whatsapp", "teamspeak", "mumble" })
            rules[p] = Models.Channels.Chat;
        foreach (var p in new[] { "spotify", "vlc", "foobar2000", "musicbee", "itunes", "aimp", "yandexmusic", "wmplayer", "winamp", "tidal", "applemusic", "deezer", "amazon music" })
            rules[p] = Models.Channels.Music;
        rules["systemsounds"] = Models.Channels.System;
        return rules;
    }
}

/// <summary>Уровни одного канала. Audience хранится, но на реальный звук пока не влияет.</summary>
/// <summary>Своя громкость и mute приложения: null означает «как у канала».</summary>
public sealed class AppOverride
{
    public double? Volume { get; set; }
    public bool? Muted { get; set; }
}

public sealed class ChannelLevel
{
    public double Creator { get; set; } = 100;
    public double Audience { get; set; } = 100;
    public bool CreatorMuted { get; set; }
    public bool AudienceMuted { get; set; }

    /// <summary>
    /// Пока false, канал не трогает громкость приложений: показывает их текущую громкость, как есть в Windows.
    /// Становится true, когда пользователь первый раз двигает фейдер или mute. Это защищает от скачка громкости при старте.
    /// </summary>
    public bool Engaged { get; set; }
}

/// <summary>Профиль: набор страниц и назначений (до 12 штук, как в Stream Control).</summary>
public sealed class Profile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Профиль";
    public string ActivePageId { get; set; } = "";
    public List<Page> Pages { get; set; } = new();
}

/// <summary>Страница: N слотов треков и N слотов действий.</summary>
public sealed class Page
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Страница";
    public List<TrackSlot> Tracks { get; set; } = new();
    public List<ActionSlot> Actions { get; set; } = new();
}

/// <summary>Слот трека: один "энкодер". Привязан к каналу.</summary>
public sealed class TrackSlot
{
    public int Index { get; set; }
    /// <summary>Идентификатор канала из <see cref="Channels"/> или null, если слот пуст.</summary>
    public string? Channel { get; set; }
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "";
    /// <summary>Цвет VU-метра в формате #RRGGBB. Пустая строка = цвет темы.</summary>
    public string Color { get; set; } = "";
}

/// <summary>Слот действия: одна кнопка.</summary>
public sealed class ActionSlot
{
    public int Index { get; set; }
    /// <summary>Тип действия (например "hotkey", "launch", "mute") или null, если слот пуст.</summary>
    public string? ActionType { get; set; }
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "";
    public Dictionary<string, string> Params { get; set; } = new();
}

/// <summary>Сопряжённая панель (планшет, браузер). Храним только хэш токена.</summary>
public sealed class PairedDevice
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public DateTimeOffset PairedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeen { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>MAC-адрес устройства (шесть байт в нижнем регистре без разделителей), если агент смог его определить при подключении.</summary>
    public string Mac { get; set; } = "";
}

/// <summary>Фиксированный набор каналов по образцу Stream 200 XLR. Список расширяемый.</summary>
public static class Channels
{
    public const string Game = "game";
    public const string Chat = "chat";
    public const string Music = "music";
    public const string System = "system";
    public const string Aux = "aux";
    public const string Microphone = "mic";
    public const string LineIn = "linein";

    public static readonly IReadOnlyList<ChannelInfo> All = new[]
    {
        new ChannelInfo(Game, "Game", ChannelKind.Playback),
        new ChannelInfo(Chat, "Chat", ChannelKind.Playback),
        new ChannelInfo(Music, "Music", ChannelKind.Playback),
        new ChannelInfo(System, "System", ChannelKind.Playback),
        new ChannelInfo(Aux, "Aux", ChannelKind.Playback),
        new ChannelInfo(Microphone, "Microphone", ChannelKind.Input),
        new ChannelInfo(LineIn, "Line In", ChannelKind.Input),
    };
}

public enum ChannelKind { Playback, Input }

public sealed record ChannelInfo(string Id, string Name, ChannelKind Kind);
