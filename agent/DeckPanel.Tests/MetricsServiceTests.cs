using DeckPanel.Core.Metrics;

namespace DeckPanel.Tests;

public class MetricsServiceTests
{
    private sealed class FakeSource : IMetricsSource
    {
        public int Calls;
        public bool Disposed;
        public bool ThrowOnce;
        public IReadOnlyList<string> Warnings { get; } = new[] { "warn" };

        public HardwareInfo GetInfo() =>
            new("Test CPU", 8, "Test GPU", 16, new[] { new DriveInfoDto("C", "System", 500) });

        public MetricsSample Sample()
        {
            var n = Interlocked.Increment(ref Calls);
            if (ThrowOnce && n == 1) throw new InvalidOperationException("boom");
            return new MetricsSample(n, new Dictionary<string, double?> { [MetricCatalog.CpuLoad] = n, [MetricCatalog.CpuTemp] = null }, new[] { 1.0 });
        }

        public void Dispose() => Disposed = true;
    }

    private static MetricsService Make(FakeSource src) => new(src) { Interval = TimeSpan.FromMilliseconds(15) };

    private static bool WaitFor(Func<bool> cond, int ms = 3000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            if (cond()) return true;
            Thread.Sleep(5);
        }
        return cond();
    }

    [Fact]
    public void Does_not_poll_without_subscribers()
    {
        var src = new FakeSource();
        using var svc = Make(src);

        Thread.Sleep(80);

        Assert.False(svc.IsRunning);
        Assert.Equal(0, src.Calls);
    }

    [Fact]
    public void First_subscriber_starts_polling_and_raises_events()
    {
        var src = new FakeSource();
        using var svc = Make(src);
        var seen = 0;
        svc.Sampled += _ => Interlocked.Increment(ref seen);

        svc.Subscribe();

        Assert.True(svc.IsRunning);
        Assert.True(WaitFor(() => Volatile.Read(ref seen) >= 3), "ожидали минимум 3 замера");
        Assert.NotNull(svc.Last);
        svc.Unsubscribe();
    }

    [Fact]
    public void Polling_stops_when_last_subscriber_leaves()
    {
        var src = new FakeSource();
        using var svc = Make(src);
        svc.Subscribe();
        svc.Subscribe();
        Assert.True(WaitFor(() => src.Calls > 0));

        svc.Unsubscribe();
        Assert.True(svc.IsRunning); // остался один подписчик
        Assert.Equal(1, svc.SubscriberCount);

        svc.Unsubscribe();
        Assert.False(svc.IsRunning);
        var after = src.Calls;
        Thread.Sleep(100);
        Assert.Equal(after, src.Calls);
    }

    [Fact]
    public void Extra_unsubscribe_does_not_go_negative()
    {
        using var svc = Make(new FakeSource());
        svc.Unsubscribe();
        svc.Unsubscribe();
        Assert.Equal(0, svc.SubscriberCount);

        svc.Subscribe();
        Assert.True(svc.IsRunning);
        svc.Unsubscribe();
    }

    [Fact]
    public void Failing_sample_does_not_kill_the_loop()
    {
        var src = new FakeSource { ThrowOnce = true };
        using var svc = Make(src);
        var seen = 0;
        svc.Sampled += _ => Interlocked.Increment(ref seen);

        svc.Subscribe();

        Assert.True(WaitFor(() => Volatile.Read(ref seen) >= 2), "после исключения замеры должны продолжиться");
        svc.Unsubscribe();
    }

    [Fact]
    public void Resubscribe_after_stop_restarts_polling()
    {
        var src = new FakeSource();
        using var svc = Make(src);
        svc.Subscribe();
        Assert.True(WaitFor(() => src.Calls > 0));
        svc.Unsubscribe();
        var before = src.Calls;

        svc.Subscribe();

        Assert.True(WaitFor(() => src.Calls > before));
        svc.Unsubscribe();
    }

    [Fact]
    public void Info_is_cached_and_dispose_disposes_source()
    {
        var src = new FakeSource();
        var svc = Make(src);

        Assert.Same(svc.Info, svc.Info);
        Assert.Equal("Test CPU", svc.Info.CpuName);
        Assert.Equal(new[] { "warn" }, svc.Warnings);

        svc.Dispose();
        Assert.True(src.Disposed);
    }

    [Fact]
    public async Task WaitForSample_returns_first_sample_after_subscribe()
    {
        using var svc = Make(new FakeSource());
        svc.Subscribe();

        var sample = await svc.WaitForSampleAsync(TimeSpan.FromSeconds(3));

        Assert.NotNull(sample);
        Assert.NotNull(svc.Last);
        svc.Unsubscribe();
    }

    [Fact]
    public async Task WaitForSample_times_out_when_nobody_is_polling()
    {
        using var svc = Make(new FakeSource());

        var sample = await svc.WaitForSampleAsync(TimeSpan.FromMilliseconds(80));

        Assert.Null(sample);
    }
}
