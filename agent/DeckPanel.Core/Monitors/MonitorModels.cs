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
    bool IsOnline);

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
public sealed record MonitorsState(
    IReadOnlyList<DisplayMonitor> Monitors,
    IReadOnlyList<DisplayProfile> Profiles,
    string? ActiveProfileId,
    string? CurrentTopology);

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
}
