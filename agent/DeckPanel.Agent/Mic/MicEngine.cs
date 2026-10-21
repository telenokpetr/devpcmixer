using DeckPanel.Core.Mic;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DeckPanel.Agent.Mic;

/// <summary>
/// Движок обработки микрофона для Windows: захватывает микрофон (WASAPI), прогоняет через <see cref="MicChain"/> и играет результат
/// на выбранное устройство вывода, обычно виртуальный кабель. Приложения выбирают другой конец кабеля как микрофон.
/// Запуск и смена устройств выполняются фоновым потоком, а <see cref="Configure"/> лишь запоминает настройки.
/// </summary>
internal sealed class MicEngine : IMicEngine
{
    private const int Rate = MicChain.SampleRate;

    private readonly ILogger _log;
    private readonly MicTap? _tap;
    private readonly MicChain _chain = new();
    private readonly object _lock = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _worker;

    private MicConfig _desired = new();
    private MicStatus _status = MicStatus.Off;
    private volatile bool _broken;

    private WasapiCapture? _capture;
    private WasapiOut? _output;
    private BufferedWaveProvider? _buffer;
    private WaveFormat? _sourceFormat;
    private string _startedKey = "";
    private double _resamplePos;
    private float _lastSample;

    public event Action<MicStatus>? StatusChanged;

    public MicMeters Meters => _chain.Meters;

    /// <summary>Микрофоны, доступные в системе. Первым помечен микрофон связи по умолчанию.</summary>
    public static IReadOnlyList<MicInput> ListInputs()
    {
        var list = new List<MicInput>();
        using var enumerator = new MMDeviceEnumerator();
        string? defaultId = null;
        try { using var d = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications); defaultId = d.ID; } catch (Exception) { }
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        {
            list.Add(new MicInput(device.ID, device.FriendlyName, device.ID == defaultId));
            device.Dispose();
        }
        return list;
    }

    public MicEngine(ILogger log, MicTap? tap = null)
    {
        _log = log;
        _tap = tap;
        _worker = new Thread(Run) { IsBackground = true, Name = "DeckPanel.Mic" };
        _worker.Start();
    }

    public MicStatus Configure(MicConfig config)
    {
        var copy = config.Clone();
        copy.Clamp();
        _chain.Configure(copy); // обработка меняется сразу, без перезапуска захвата
        lock (_lock) _desired = copy;
        _wake.Release();
        lock (_lock) return _status;
    }

    // ---------------------------------------------------------------- фоновый поток

    private void Run()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                _wake.Wait(TimeSpan.FromSeconds(2), _cts.Token);
                while (_wake.CurrentCount > 0) _wake.Wait(0);
                Reconcile();
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Сбой обработки микрофона");
                StopStreams();
                SetStatus(new MicStatus(true, false, $"Ошибка обработки микрофона: {ex.Message}"));
            }
        }
        StopStreams();
    }

    private void Reconcile()
    {
        MicConfig cfg;
        lock (_lock) cfg = _desired;

        if (!cfg.Enabled)
        {
            StopStreams();
            SetStatus(MicStatus.Off);
            return;
        }

        var key = $"{cfg.InputDeviceId}|{cfg.OutputDeviceId}";
        if (!_broken && _capture is not null && key == _startedKey) return; // уже работает с этими устройствами

        StopStreams();
        _broken = false;

        if (string.IsNullOrEmpty(cfg.OutputDeviceId))
        {
            SetStatus(new MicStatus(true, false, "Выберите устройство вывода: виртуальный кабель, с другого конца которого приложения возьмут микрофон"));
            return;
        }

        using var enumerator = new MMDeviceEnumerator();
        MMDevice output;
        try { output = enumerator.GetDevice(cfg.OutputDeviceId); }
        catch (Exception)
        {
            SetStatus(new MicStatus(true, false, "Устройство вывода не найдено или отключено. Выберите его заново."));
            return;
        }
        if (output.State != DeviceState.Active)
        {
            SetStatus(new MicStatus(true, false, $"Устройство «{output.FriendlyName}» сейчас недоступно"));
            return;
        }
        if (IsDefaultRender(enumerator, output.ID))
        {
            SetStatus(new MicStatus(true, false, $"«{output.FriendlyName}» это основное устройство вывода: ваш голос зазвучал бы в наушниках. Выберите виртуальный кабель."));
            return;
        }

        MMDevice input;
        try
        {
            input = string.IsNullOrEmpty(cfg.InputDeviceId)
                ? enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications)
                : enumerator.GetDevice(cfg.InputDeviceId);
        }
        catch (Exception)
        {
            SetStatus(new MicStatus(true, false, "Микрофон не найден"));
            return;
        }

        try
        {
            var buffer = new BufferedWaveProvider(WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2))
            {
                BufferDuration = TimeSpan.FromMilliseconds(400),
                DiscardOnBufferOverflow = true,
            };
            var wasapiOut = new WasapiOut(output, AudioClientShareMode.Shared, true, 40);
            wasapiOut.Init(buffer);

            var capture = new WasapiCapture(input, false, 20);
            _sourceFormat = capture.WaveFormat;
            if (!(_sourceFormat.Encoding == WaveFormatEncoding.IeeeFloat && _sourceFormat.BitsPerSample == 32)
                && !(_sourceFormat.Encoding == WaveFormatEncoding.Pcm && _sourceFormat.BitsPerSample == 16)
                && !(_sourceFormat.Encoding == WaveFormatEncoding.Extensible && _sourceFormat.BitsPerSample is 32 or 16))
            {
                wasapiOut.Dispose(); capture.Dispose();
                SetStatus(new MicStatus(true, false, $"Формат микрофона не поддерживается: {_sourceFormat}"));
                return;
            }

            _buffer = buffer;
            _output = wasapiOut;
            _capture = capture;
            _resamplePos = 0;
            _lastSample = 0;
            capture.DataAvailable += OnData;
            capture.RecordingStopped += (_, e) =>
            {
                if (e.Exception is not null) _log.LogWarning(e.Exception, "Захват микрофона остановился");
                _broken = true;
                _wake.Release();
            };
            wasapiOut.PlaybackStopped += (_, e) =>
            {
                if (e.Exception is not null) _log.LogWarning(e.Exception, "Вывод микрофона остановился");
                _broken = true;
                _wake.Release();
            };
            // Windows помнит громкость приложения для устройства: если раньше она была занижена, голос на кабеле будет тихим или беззвучным
            wasapiOut.Play();
            DeckPanel.Agent.Audio.OwnSessionVolume.Reset(output);
            capture.StartRecording();
            _startedKey = key;
            _log.LogInformation("Обработка микрофона: «{In}» → «{Out}», формат захвата {Format}", input.FriendlyName, output.FriendlyName, _sourceFormat);
            SetStatus(new MicStatus(true, true, $"Микрофон «{input.FriendlyName}» → «{output.FriendlyName}»"));
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Не удалось запустить обработку микрофона");
            StopStreams();
            SetStatus(new MicStatus(true, false, $"Не удалось запустить: {ex.Message}"));
        }
    }

    private static bool IsDefaultRender(MMDeviceEnumerator enumerator, string deviceId)
    {
        foreach (var role in new[] { Role.Multimedia, Role.Console, Role.Communications })
        {
            try
            {
                using var d = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, role);
                if (string.Equals(d.ID, deviceId, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch (Exception) { }
        }
        return false;
    }

    // ---------------------------------------------------------------- обработка

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var format = _sourceFormat;
        var buffer = _buffer;
        if (format is null || buffer is null || e.BytesRecorded == 0) return;

        var channels = Math.Max(1, format.Channels);
        var bytesPerSample = format.BitsPerSample / 8;
        var frames = e.BytesRecorded / (bytesPerSample * channels);
        var mono = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            float sum = 0;
            for (var c = 0; c < channels; c++)
            {
                var at = (i * channels + c) * bytesPerSample;
                sum += bytesPerSample == 4 ? BitConverter.ToSingle(e.Buffer, at) : BitConverter.ToInt16(e.Buffer, at) / 32768f;
            }
            mono[i] = sum / channels;
        }

        var samples = format.SampleRate == Rate ? mono : Resample(mono, format.SampleRate);
        _chain.Process(samples, 0, samples.Length);
        _tap?.Write(samples, samples.Length);

        // в стерео: один канал в оба; лишнюю накопившуюся задержку (разные часы устройств) сбрасываем
        if (buffer.BufferedDuration > TimeSpan.FromMilliseconds(160)) buffer.ClearBuffer();
        var bytes = new byte[samples.Length * 8];
        for (var i = 0; i < samples.Length; i++)
        {
            var b = BitConverter.GetBytes(samples[i]);
            Buffer.BlockCopy(b, 0, bytes, i * 8, 4);
            Buffer.BlockCopy(b, 0, bytes, i * 8 + 4, 4);
        }
        buffer.AddSamples(bytes, 0, bytes.Length);
    }

    /// <summary>Линейная передискретизация до 48 кГц с переносом положения между блоками. Для голоса качества достаточно.</summary>
    private float[] Resample(float[] input, int sourceRate)
    {
        var step = (double)sourceRate / Rate;
        var output = new List<float>((int)(input.Length / step) + 2);
        var pos = _resamplePos;
        while (pos < input.Length)
        {
            var i = (int)Math.Floor(pos);
            var frac = (float)(pos - i);
            var a = i == 0 && pos < 1 ? (i - 1 < 0 ? _lastSample : input[i - 1]) : input[Math.Max(i, 0)];
            var b = i + 1 < input.Length ? input[i + 1] : input[i];
            output.Add(a + (b - a) * frac);
            pos += step;
        }
        _resamplePos = pos - input.Length;
        _lastSample = input.Length > 0 ? input[^1] : _lastSample;
        return output.ToArray();
    }

    // ---------------------------------------------------------------- служебное

    private void StopStreams()
    {
        var capture = _capture;
        var output = _output;
        _capture = null;
        _output = null;
        _buffer = null;
        _startedKey = "";
        try { capture?.StopRecording(); } catch (Exception) { }
        try { capture?.Dispose(); } catch (Exception) { }
        try { output?.Stop(); } catch (Exception) { }
        try { output?.Dispose(); } catch (Exception) { }
    }

    private void SetStatus(MicStatus status)
    {
        lock (_lock)
        {
            if (_status == status) return;
            _status = status;
        }
        StatusChanged?.Invoke(status);
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (_worker.IsAlive) _worker.Join(TimeSpan.FromSeconds(4));
        _wake.Dispose();
        _cts.Dispose();
    }
}
