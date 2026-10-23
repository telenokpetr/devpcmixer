namespace DeckPanel.Core.Audio;

/// <summary>Пауза между попытками связи с устройством: растёт с каждой неудачей, чтобы недоступное устройство не нагружало Bluetooth и журнал.</summary>
public static class ReconnectBackoff
{
    public static TimeSpan Delay(int failures, int firstSeconds = 3, int maxSeconds = 60)
    {
        var seconds = firstSeconds * Math.Pow(2, Math.Clamp(failures - 1, 0, 10));
        return TimeSpan.FromSeconds(Math.Min(seconds, maxSeconds));
    }
}
