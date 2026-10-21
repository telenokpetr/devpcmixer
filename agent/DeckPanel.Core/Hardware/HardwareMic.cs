namespace DeckPanel.Core.Hardware;

/// <summary>
/// Микрофон на консоли ESP32-S3 (I2S, например INMP441): консоль шлёт звук агенту, агент играет его на выбранное устройство
/// (обычно виртуальный кабель). Голосовой помощник слушает другой конец кабеля как обычный микрофон.
/// </summary>
public sealed class HardwareMicConfig
{
    public bool Enabled { get; set; }
    /// <summary>Устройство вывода для звука консоли, как правило виртуальный кабель.</summary>
    public string? OutputDeviceId { get; set; }
    public double GainDb { get; set; } = 6;

    public void Clamp()
    {
        if (!double.IsFinite(GainDb)) GainDb = 6;
        GainDb = Math.Clamp(GainDb, -12, 30);
    }
}

/// <summary>Приёмник звука с консоли: моно, 16 бит, 16 кГц.</summary>
public interface IHardwareMicSink : IDisposable
{
    void Write(ReadOnlySpan<short> samples);
}

public static class HardwareMic
{
    public const int SampleRate = 16000;
    public const string FrameCommand = "MIC";
    public const string StartCommand = "MIC_ON";
    public const string StopCommand = "MIC_OFF";

    /// <summary>Декодирует строку «MIC &lt;base64&gt;» в отсчёты 16 бит. null, если кадр повреждён.</summary>
    public static short[]? DecodeFrame(string base64)
    {
        if (string.IsNullOrEmpty(base64) || base64.Length > 4096) return null;
        try
        {
            var bytes = Convert.FromBase64String(base64);
            if (bytes.Length < 2 || bytes.Length % 2 != 0 || bytes.Length > 2048) return null;
            var samples = new short[bytes.Length / 2];
            Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
            return samples;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Из 16 кГц моно в 48 кГц стерео (float) с линейной интерполяцией и усилением. Возвращает 6 значений на входной отсчёт.</summary>
    public static float[] ToStereo48k(ReadOnlySpan<short> samples, double gainDb, ref float previous)
    {
        var gain = (float)Math.Pow(10, gainDb / 20.0);
        var output = new float[samples.Length * 6];
        var prev = previous;
        for (var i = 0; i < samples.Length; i++)
        {
            var current = samples[i] / 32768f * gain;
            for (var k = 0; k < 3; k++)
            {
                var v = Math.Clamp(prev + (current - prev) * (k + 1) / 3f, -1f, 1f);
                output[(i * 3 + k) * 2] = v;
                output[(i * 3 + k) * 2 + 1] = v;
            }
            prev = current;
        }
        previous = prev;
        return output;
    }
}
