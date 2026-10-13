namespace DeckPanel.Core.Metrics;

/// <summary>
/// Опрашивает источник метрик, пока есть хотя бы один подписчик. Без подписчиков датчики не читаются,
/// поэтому агент в простое не тратит процессор.
/// </summary>
public sealed class MetricsService : IDisposable
{
    private readonly IMetricsSource _source;
    private readonly object _lock = new();
    private int _subscribers;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private MetricsSample? _last;
    private HardwareInfo? _info;

    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Вызывается из потока опроса при каждом новом замере.</summary>
    public event Action<MetricsSample>? Sampled;

    public MetricsService(IMetricsSource source) => _source = source;

    public int SubscriberCount { get { lock (_lock) return _subscribers; } }
    public bool IsRunning { get { lock (_lock) return _loop is not null; } }
    public MetricsSample? Last { get { lock (_lock) return _last; } }
    public IReadOnlyList<string> Warnings => _source.Warnings;

    public HardwareInfo Info
    {
        get
        {
            lock (_lock) return _info ??= _source.GetInfo();
        }
    }

    /// <summary>
    /// Ждёт первый замер, если его ещё не было. Предупреждения источника (например, про права администратора)
    /// становятся известны только после первого опроса, поэтому сведения панели отправляются после него.
    /// </summary>
    public async Task<MetricsSample?> WaitForSampleAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        if (Last is { } ready) return ready;

        var tcs = new TaskCompletionSource<MetricsSample>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(MetricsSample s) => tcs.TrySetResult(s);
        Sampled += Handler;
        try
        {
            if (Last is { } raced) return raced; // замер мог прийти между проверкой и подпиской
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeout, ct));
            return done == tcs.Task ? tcs.Task.Result : Last;
        }
        catch (OperationCanceledException) { return null; }
        finally { Sampled -= Handler; }
    }

    public void Subscribe()
    {
        lock (_lock)
        {
            if (++_subscribers != 1) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _loop = Task.Run(() => RunAsync(ct));
        }
    }

    public void Unsubscribe()
    {
        Task? loop;
        CancellationTokenSource? cts;
        lock (_lock)
        {
            if (_subscribers == 0) return;
            if (--_subscribers != 0) return;
            cts = _cts;
            loop = _loop;
            _cts = null;
            _loop = null;
        }
        cts?.Cancel();
        try { loop?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        cts?.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            do
            {
                MetricsSample sample;
                try { sample = _source.Sample(); }
                catch (Exception) { continue; } // один сбойный замер не должен ронять поток
                lock (_lock) _last = sample;
                Sampled?.Invoke(sample);
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        lock (_lock) _subscribers = 1; // Unsubscribe остановит цикл
        Unsubscribe();
        _source.Dispose();
    }
}
