namespace DeckPanel.Core.Audio;

public static class MixNames
{
    public const string Creator = "creator";
    public const string Audience = "audience";

    public static bool IsValid(string? mix) => mix is Creator or Audience;
}

/// <summary>Состояние одного канала для панели.</summary>
/// <param name="Creator">Громкость микса Creator, 0..100.</param>
/// <param name="Audience">Громкость микса Audience, 0..100. Определяет уровень приложения на выходе Audience.</param>
/// <param name="Available">false, если у канала нет источника (например, нет микрофона).</param>
/// <param name="Engaged">true, если канал управляет приложениями. Пока канал не тронут, приложения сохраняют свою громкость.</param>
public sealed record ChannelState(
    string Id,
    double Creator,
    double Audience,
    bool CreatorMuted,
    bool AudienceMuted,
    bool Available,
    bool Engaged);

/// <summary>Приложение (все его аудиосессии вместе) и канал, к которому оно привязано.</summary>
public sealed record AppState(
    string Process,
    string Name,
    string Channel,
    double Volume,
    bool Muted,
    bool Active,
    bool Custom = false,
    string? Output = null,
    string? DeviceId = null);

/// <summary>Аудиоустройство воспроизведения или записи Windows.</summary>
public sealed record AudioDeviceDef(
    string Id,
    string Name,
    bool IsDefault,
    bool IsDefaultCommunications,
    string Flow = "render",
    float Volume = 1.0f,
    bool Muted = false,
    bool VolumeAvailable = true,
    string VolumeSource = "windows");

public sealed record MixerState(
    string ActiveMix,
    bool Link,
    bool MuteAll,
    string? Device,
    IReadOnlyList<ChannelState> Channels,
    IReadOnlyList<AppState> Apps,
    IReadOnlyList<AudioDeviceDef>? Devices = null,
    string? AudienceDeviceId = null,
    AudienceStatus? Audience = null,
    bool CanRouteApps = false);

/// <summary>Уровни сигнала по каналам, 0..100 по шкале от -60 до 0 дБ.</summary>
public sealed record VuSample(long Timestamp, IReadOnlyDictionary<string, int> Levels);

public static class VuMath
{
    public const double FloorDb = -60;

    /// <summary>Линейная амплитуда 0..1 в целый уровень 0..100 по шкале дБ. Тишина даёт 0.</summary>
    public static int PeakToLevel(float peak)
    {
        if (float.IsNaN(peak) || peak <= 1e-6f) return 0;
        var db = 20 * Math.Log10(Math.Min(1.0, peak));
        var level = (db - FloorDb) / -FloorDb;
        return (int)Math.Round(Math.Clamp(level, 0, 1) * 100);
    }
}
