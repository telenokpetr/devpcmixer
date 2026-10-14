namespace DeckPanel.Core.Actions;

public sealed record ActionParamDef(
    string Name,
    string Label,
    string Type,
    IReadOnlyList<string>? Options = null,
    string? DefaultValue = null);

public sealed record ActionDescriptor(
    string Type,
    string Name,
    string Category,
    string DefaultIcon,
    IReadOnlyList<ActionParamDef> Parameters);

public sealed record ActionResult(bool Success, string? Error = null);

public sealed record ActionSlotState(
    bool Active,
    string? Title = null,
    string? Subtitle = null,
    string? Icon = null);

public sealed record MediaState(
    bool IsPlaying,
    string? Title,
    string? Artist,
    string? Album);

public sealed record ObsState(
    bool Connected,
    bool Streaming,
    bool Recording,
    string? CurrentScene,
    IReadOnlyList<string> Scenes);

public sealed record DiscordState(
    bool Connected,
    bool Muted,
    bool Deafened,
    string? Username = null);

public static class ActionCategories
{
    public const string Media = "Медиа";
    public const string Obs = "OBS Studio";
    public const string Discord = "Discord";
    public const string System = "Система";
    public const string Audio = "Аудио";
    public const string Navigation = "Навигация";
    public const string Metrics = "Метрики";
}
