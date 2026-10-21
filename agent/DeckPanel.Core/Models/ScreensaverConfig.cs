namespace DeckPanel.Core.Models;

public sealed class ScreensaverConfig
{
    public bool AllMonitors { get; set; }
    public bool ShowWeather { get; set; } = true;
    public bool ShowSystem { get; set; } = true;
    public bool ShowAudio { get; set; } = true;
}

/// <summary>Read-only local IPC contract. Never includes pairing credentials or the agent config.</summary>
public sealed record ScreensaverSnapshot(ScreensaverConfig Settings,
    DeckPanel.Core.Weather.WeatherInfo? Weather, IReadOnlyDictionary<string, double?> Metrics, double? Master,
    double? MainVolume = null, bool MainMuted = false, DeckPanel.Core.Network.InternetState? Internet = null)
{
    public ScreensaverSnapshot WithMainOutput(IReadOnlyList<DeckPanel.Core.Audio.AudioDeviceDef> devices)
    {
        var main = devices.FirstOrDefault(d => d.Flow == "render" && d.IsDefault);
        return this with
        {
            MainVolume = main is { VolumeAvailable: true } && float.IsFinite(main.Volume)
                ? Math.Clamp(main.Volume * 100d, 0, 100) : null,
            MainMuted = main?.Muted ?? false,
        };
    }
}

public static class ScreensaverPipe
{
    public static string Name => "DeckPanel-Saver-" + Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Environment.UserName)))[..16];
}
