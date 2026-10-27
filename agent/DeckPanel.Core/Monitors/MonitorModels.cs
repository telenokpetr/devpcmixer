namespace DeckPanel.Core.Monitors;

/// <summary>
/// Описание видеовхода монитора по стандарту VESA MCCS (VCP 0x60).
/// </summary>
public sealed record MonitorInputDef(int Code, string Name);

/// <summary>
/// Монитор или дисплей, обнаруженный в системе.
/// </summary>
public sealed record DisplayMonitor(
    string Id,
    string Name,
    bool IsInternal,
    int? Brightness,
    int? Contrast,
    IReadOnlyList<string> SupportedCapabilities,
    IReadOnlyList<MonitorInputDef> Inputs,
    int? ActiveInput,
    bool IsOnline,
    string? Device = null,
    int X = 0,
    int Y = 0,
    int Width = 0,
    int Height = 0,
    bool IsPrimary = false,
    int Dim = 0,
    bool CursorLocked = false);

/// <summary>Прямоугольник экрана в пикселях рабочего стола (общие координаты всех мониторов).</summary>
public sealed record ScreenRect(int X, int Y, int Width, int Height)
{
    public int CenterX => X + Width / 2;
    public int CenterY => Y + Height / 2;
}

/// <summary>
/// Именованный профиль дисплеев (топология, разрешения, частоты, позиции).
/// </summary>
public sealed record DisplayProfile(
    string Id,
    string Name,
    string? Topology = null,
    string? EncodedConfig = null);

/// <summary>
/// Полный снимок состояния мониторов и профилей дисплеев для панели.
/// </summary>
/// <summary>Пресет изображения для списка в панели.</summary>
public sealed record ImagePreset(string Id, string Name);

public sealed record MonitorsState(
    IReadOnlyList<DisplayMonitor> Monitors,
    IReadOnlyList<DisplayProfile> Profiles,
    string? ActiveProfileId,
    string? CurrentTopology,
    MonitorsNotice? Notice = null,
    IReadOnlyDictionary<string, string>? AppMonitors = null,
    IReadOnlyList<string>? AppMouseLock = null,
    IReadOnlyList<ImagePreset>? ImagePresets = null,
    bool LinkBrightness = false);

/// <summary>Итог последней долгой команды (смена режима экранов, применение профиля) для показа в панели.</summary>
public sealed record MonitorsNotice(bool Ok, string Message, long At);

/// <summary>
/// Константы возможностей монитора.
/// </summary>
public static class MonitorCapabilities
{
    public const string Brightness = "brightness";
    public const string Contrast = "contrast";
    public const string Input = "input";
}

/// <summary>
/// Имена стандартных топологий CCD API Windows.
/// </summary>
public static class DisplayTopologies
{
    public const string Internal = "internal";
    public const string Clone = "clone";
    public const string Extend = "extend";
    public const string External = "external";

    public static bool IsValid(string? topology) =>
        topology is Internal or Clone or Extend or External;

    /// <summary>Понятное название режима для сообщений пользователю.</summary>
    public static string Describe(string topology) => topology switch
    {
        Internal => "только основной экран",
        Clone => "дублирование экранов",
        Extend => "расширение рабочего стола",
        External => "только второй экран",
        _ => topology,
    };
}
