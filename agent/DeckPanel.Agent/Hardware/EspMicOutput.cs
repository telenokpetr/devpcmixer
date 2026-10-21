using DeckPanel.Core.Hardware;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DeckPanel.Agent.Hardware;

/// <summary>Играет звук микрофона консоли ESP32 на выбранное устройство (виртуальный кабель). Устройство открывается при первом кадре.</summary>
internal sealed class EspMicOutput : IHardwareMicSink
{
    private readonly HardwareMicConfig _config;
    private readonly ILogger _log;
    private readonly object _lock = new();
    private BufferedWaveProvider? _buffer;
    private WasapiOut? _output;
    private string? _openedFor;
    private float _previous;
    private DateTime _retryAt = DateTime.MinValue;

    public EspMicOutput(HardwareMicConfig config, ILogger log)
    {
        _config = config;
        _log = log;
    }

    public void Write(ReadOnlySpan<short> samples)
    {
        lock (_lock)
        {
            if (!EnsureOutput()) return;
            var stereo = HardwareMic.ToStereo48k(samples, _config.GainDb, ref _previous);
            var bytes = new byte[stereo.Length * 4];
            Buffer.BlockCopy(stereo, 0, bytes, 0, bytes.Length);
            if (_buffer!.BufferedDuration > TimeSpan.FromMilliseconds(250)) _buffer.ClearBuffer(); // часы консоли и ПК расходятся: срезаем накопившуюся задержку
            _buffer.AddSamples(bytes, 0, bytes.Length);
        }
    }

    private bool EnsureOutput()
    {
        var id = _config.OutputDeviceId;
        if (string.IsNullOrEmpty(id)) return false;
        if (_output is not null && _openedFor == id) return true;
        if (DateTime.UtcNow < _retryAt) return false;

        Close();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var device = enumerator.GetDevice(id);
            foreach (var role in new[] { Role.Multimedia, Role.Console, Role.Communications })
            {
                try
                {
                    using var d = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, role);
                    if (string.Equals(d.ID, id, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("это основное устройство вывода: голос зазвучит в наушниках");
                }
                catch (InvalidOperationException) { throw; }
                catch (Exception) { }
            }
            _buffer = new BufferedWaveProvider(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2))
            {
                BufferDuration = TimeSpan.FromMilliseconds(500),
                DiscardOnBufferOverflow = true,
            };
            _output = new WasapiOut(device, AudioClientShareMode.Shared, true, 60);
            _output.Init(_buffer);
            // Windows помнит громкость приложения для устройства: если раньше она была занижена, голос на кабеле будет тихим или беззвучным
            _output.Play();
            DeckPanel.Agent.Audio.OwnSessionVolume.Reset(device);
            _openedFor = id;
            _log.LogInformation("Микрофон консоли ESP32 → «{Device}»", device.FriendlyName);
            return true;
        }
        catch (Exception ex)
        {
            _log.LogWarning("Не удалось открыть устройство для микрофона консоли: {Message}", ex.Message);
            Close();
            _retryAt = DateTime.UtcNow.AddSeconds(10);
            return false;
        }
    }

    private void Close()
    {
        try { _output?.Stop(); } catch (Exception) { }
        try { _output?.Dispose(); } catch (Exception) { }
        _output = null;
        _buffer = null;
        _openedFor = null;
    }

    public void Dispose()
    {
        lock (_lock) Close();
    }
}
