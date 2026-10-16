using DeckPanel.Core.Audio;
using DeckPanel.Core.Mic;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DeckPanel.Agent.Audio.Loopback;

/// <summary>
/// Выход Audience. Захватывает звук приложений отдельно (process loopback, обычное воспроизведение не затрагивается),
/// смешивает с уровнями Audience и играет смесь на выбранное устройство, обычно виртуальный кабель. OBS берёт звук
/// с выхода этого кабеля. Все тяжёлые операции (запуск захватов и вывода) выполняет фоновый поток,
/// а <see cref="Update"/> лишь запоминает набор источников и сразу применяет новые усиления.
/// </summary>
internal sealed class AudienceEngine : IAudienceEngine
{
    private const int MaxCaptures = 16;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);
    private const int MinWindowsBuild = 19041; // Windows 10 версии 2004: с неё доступен захват отдельного процесса

    private sealed record ActiveCapture(ProcessLoopbackCapture Capture, int RootPid);

    private readonly ILogger _log;
    private readonly MicTap? _micTap;
    private readonly AudienceMixer _mixer = new(ProcessLoopbackCapture.SampleRate);
    private readonly object _lock = new();
    private readonly Dictionary<string, ActiveCapture> _captures = new();
    private readonly Dictionary<string, DateTime> _retryAfter = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _worker;

    private AudienceFeed _feed = AudienceFeed.Off;
    private AudienceStatus _status = AudienceStatus.Off;
    private WasapiOut? _output;
    private string? _outputDeviceId;
    private string? _outputName;
    private volatile bool _outputBroken;
    private int _failedCaptures;

    public event Action<AudienceStatus>? StatusChanged;

    public AudienceEngine(ILogger log, MicTap? micTap = null)
    {
        _log = log;
        _micTap = micTap;
        _worker = new Thread(Run) { IsBackground = true, Name = "DeckPanel.Audience" };
        _worker.Start();
    }

    public AudienceStatus Update(AudienceFeed feed)
    {
        lock (_lock)
        {
            _feed = feed;
            // Новые усиления применяем сразу, без ожидания фонового потока: движение фейдера должно быть слышно мгновенно.
            foreach (var source in feed.Sources)
                if (_captures.ContainsKey(source.Key)) ApplyGain(source);
        }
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
                _wake.Wait(TimeSpan.FromSeconds(1), _cts.Token);
                while (_wake.CurrentCount > 0) _wake.Wait(0); // несколько обновлений подряд обрабатываем одним проходом
                Reconcile();
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Сбой выхода Audience");
                SetStatus(new AudienceStatus(true, false, $"Ошибка выхода Audience: {ex.Message}", 0));
            }
        }
        Shutdown();
    }

    private void Reconcile()
    {
        AudienceFeed feed;
        lock (_lock) feed = _feed;

        if (feed.DeviceId is null)
        {
            Shutdown();
            SetStatus(AudienceStatus.Off);
            return;
        }

        if (Environment.OSVersion.Version.Build < MinWindowsBuild)
        {
            SetStatus(new AudienceStatus(true, false, "Выход Audience требует Windows 10 версии 2004 или новее", 0));
            return;
        }

        if (!EnsureOutput(feed.DeviceId)) return;
        AttachMic();

        // Какие приложения должны быть захвачены: с корнем дерева процессов
        var desired = new Dictionary<string, (AudienceSource Source, int Root)>();
        foreach (var source in feed.Sources.Take(MaxCaptures))
        {
            var root = ProcessTree.RootPid(source.ProcessId);
            if (root == Environment.ProcessId) continue; // собственный выход: захват создал бы петлю обратной связи
            desired[source.Key] = (source, root);
        }

        // Останавливаем лишнее и то, что перезапустилось под другим pid
        foreach (var key in _captures.Keys.ToList())
        {
            if (desired.TryGetValue(key, out var d) && d.Root == _captures[key].RootPid) continue;
            StopCapture(key);
        }

        // Запускаем недостающее. Запуск может занять секунды, поэтому он только здесь.
        _failedCaptures = 0;
        foreach (var (key, d) in desired)
        {
            if (_captures.ContainsKey(key)) continue;
            if (_retryAfter.TryGetValue(key, out var until) && DateTime.UtcNow < until)
            {
                _failedCaptures++;
                continue;
            }

            try
            {
                var capture = ProcessLoopbackCapture.Start(d.Root, _mixer.Ring(key));
                lock (_lock) _captures[key] = new ActiveCapture(capture, d.Root);
                _retryAfter.Remove(key);
                _log.LogInformation("Audience: захват {App} (pid {Pid})", d.Source.Process, d.Root);
            }
            catch (Exception ex)
            {
                _failedCaptures++;
                _retryAfter[key] = DateTime.UtcNow + RetryDelay;
                _mixer.Remove(key);
                _log.LogDebug("Audience: не удалось захватить {App}: {Message}", d.Source.Process, ex.Message);
            }
        }

        // Усиления для всех живых захватов
        lock (_lock)
            foreach (var source in feed.Sources)
                if (_captures.ContainsKey(source.Key)) ApplyGain(source);

        if (_log.IsEnabled(LogLevel.Debug))
            _log.LogDebug("Audience: {Sources}", string.Join("; ", feed.Sources.Select(s =>
                $"{s.Key} gain={s.Gain:0.####} captured={_captures.ContainsKey(s.Key)} outPeak={_mixer.PeakOf(s.Key):0.####}")));

        var audible = feed.Sources.Count(s => s.Gain > 0 && _captures.ContainsKey(s.Key));
        var message = $"Audience → {_outputName}: приложений в эфире {audible}";
        if (_failedCaptures > 0) message += $", не удалось захватить {_failedCaptures}";
        SetStatus(new AudienceStatus(true, true, message, _captures.Count));
    }

    private bool EnsureOutput(string deviceId)
    {
        if (_output is not null && _outputDeviceId == deviceId && !_outputBroken) return true;

        StopOutput();
        _outputBroken = false;

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            MMDevice device;
            try { device = enumerator.GetDevice(deviceId); }
            catch (Exception)
            {
                SetStatus(new AudienceStatus(true, false, "Устройство Audience не найдено или отключено. Выберите его заново.", 0));
                return false;
            }

            if (device.State != DeviceState.Active)
            {
                SetStatus(new AudienceStatus(true, false, $"Устройство «{device.FriendlyName}» сейчас недоступно", 0));
                return false;
            }

            // Если играть на то же устройство, что слушает Creator, зрительский микс удвоит звук в наушниках
            if (IsDefaultRender(enumerator, deviceId))
            {
                SetStatus(new AudienceStatus(true, false,
                    $"«{device.FriendlyName}» это основное устройство вывода: звук удвоится в ваших наушниках. Выберите виртуальный кабель или другое устройство.", 0));
                return false;
            }

            var output = new WasapiOut(device, AudioClientShareMode.Shared, true, 60);
            output.PlaybackStopped += (_, e) =>
            {
                if (e.Exception is not null) _log.LogWarning(e.Exception, "Вывод Audience остановился");
                _outputBroken = true;
                _wake.Release();
            };
            output.Init(new MixerSampleProvider(_mixer).ToWaveProvider());
            output.Play();

            _output = output;
            _outputDeviceId = deviceId;
            _outputName = device.FriendlyName;
            _log.LogInformation("Audience: вывод на «{Device}»", _outputName);
            return true;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Не удалось открыть выход Audience");
            SetStatus(new AudienceStatus(true, false, $"Не удалось открыть устройство Audience: {ex.Message}", 0));
            return false;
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
            catch (Exception) { /* нет устройства по умолчанию для этой роли */ }
        }
        return false;
    }

    private void ApplyGain(AudienceSource source)
    {
        _mixer.SetLevel(source.Key, source.Level);
        _mixer.SetCompensation(source.Key, source.Compensation);
    }

    private void StopCapture(string key)
    {
        ActiveCapture? capture;
        lock (_lock)
        {
            _captures.Remove(key, out capture);
            _mixer.Remove(key);
        }
        try { capture?.Capture.Dispose(); } catch (Exception) { }
    }

    private void StopOutput()
    {
        var output = _output;
        _output = null;
        _outputDeviceId = null;
        if (output is null) return;
        try { output.Stop(); } catch (Exception) { }
        try { output.Dispose(); } catch (Exception) { }
    }

    /// <summary>Голос из обработки микрофона идёт в микс как ещё один источник; уровень применяет сам микрофон.</summary>
    private void AttachMic()
    {
        if (_micTap is null) return;
        if (_micTap.Level > 0f)
        {
            _micTap.Ring = _mixer.Ring(MicKey);
            _mixer.SetLevel(MicKey, 1f);
            _mixer.SetCompensation(MicKey, 1f);
        }
        else DetachMic();
    }

    private void DetachMic()
    {
        if (_micTap is null) return;
        _micTap.Ring = null;
        _mixer.Remove(MicKey);
    }

    private const string MicKey = "mic:processed";

    private void Shutdown()
    {
        DetachMic();
        foreach (var key in _captures.Keys.ToList()) StopCapture(key);
        _retryAfter.Clear();
        StopOutput();
    }

    private void SetStatus(AudienceStatus status)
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
        if (_worker.IsAlive) _worker.Join(TimeSpan.FromSeconds(5));
        _wake.Dispose();
        _cts.Dispose();
    }

    /// <summary>Мост между смесителем и звуковым выводом NAudio.</summary>
    private sealed class MixerSampleProvider : ISampleProvider
    {
        private readonly AudienceMixer _mixer;

        public MixerSampleProvider(AudienceMixer mixer)
        {
            _mixer = mixer;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(mixer.SampleRate, AudienceMixer.Channels);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count) => _mixer.Read(buffer, offset, count);
    }
}
