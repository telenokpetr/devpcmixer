using DeckPanel.Agent.Server;
using DeckPanel.Core.Alerts;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Metrics;

namespace DeckPanel.Tests;

public class AlertTests
{
    private static MetricsSample Sample(params (string Key, double Value)[] values) =>
        new(0, values.ToDictionary(v => v.Key, v => (double?)v.Value), Array.Empty<double>());

    [Fact]
    public void SameKeyRepeatsOnlyAfterCooldown()
    {
        var now = DateTimeOffset.UnixEpoch;
        var alerts = new AlertService(() => now);
        var raised = new List<AlertItem>();
        alerts.Raised += raised.Add;

        alerts.Raise(AlertLevels.Warning, "Тест", "Первое", "k", TimeSpan.FromMinutes(10));
        now += TimeSpan.FromMinutes(5);
        alerts.Raise(AlertLevels.Warning, "Тест", "Второе", "k", TimeSpan.FromMinutes(10));
        now += TimeSpan.FromMinutes(6);
        alerts.Raise(AlertLevels.Warning, "Тест", "Третье", "k", TimeSpan.FromMinutes(10));

        Assert.Equal(new[] { "Первое", "Третье" }, raised.Select(a => a.Text));
    }

    [Fact]
    public void AlertWithoutKeyIsAlwaysShownAndBadLevelBecomesInfo()
    {
        var alerts = new AlertService();
        var raised = new List<AlertItem>();
        alerts.Raised += raised.Add;
        alerts.Raise("странный", "Напоминание", "Выпить воду");
        alerts.Raise(AlertLevels.Info, "Напоминание", "Выпить воду");
        Assert.Equal(2, raised.Count);
        Assert.All(raised, a => Assert.Equal(AlertLevels.Info, a.Level));
        Assert.Null(alerts.Raise(AlertLevels.Info, " ", " "));
    }

    [Fact]
    public void OverheatNeedsSeveralSamplesInARow()
    {
        var alerts = new AlertService();
        var raised = new List<AlertItem>();
        alerts.Raised += raised.Add;
        var rules = new MetricAlerts(alerts);

        rules.Evaluate(Sample((MetricCatalog.CpuTemp, 95)));
        rules.Evaluate(Sample((MetricCatalog.CpuTemp, 95)));
        rules.Evaluate(Sample((MetricCatalog.CpuTemp, 60)));      // серия прервалась
        rules.Evaluate(Sample((MetricCatalog.CpuTemp, 95)));
        rules.Evaluate(Sample((MetricCatalog.CpuTemp, 95)));
        Assert.Empty(raised);
        rules.Evaluate(Sample((MetricCatalog.CpuTemp, 95)));
        Assert.Single(raised);
        Assert.Equal(AlertLevels.Critical, raised[0].Level);
    }

    [Fact]
    public void FullDiskWarnsImmediatelyAndOnlyOncePerCooldown()
    {
        var alerts = new AlertService();
        var raised = new List<AlertItem>();
        alerts.Raised += raised.Add;
        var rules = new MetricAlerts(alerts);
        for (var i = 0; i < 5; i++) rules.Evaluate(Sample((MetricCatalog.DiskUsedPrefix + "C", 97)));
        Assert.Single(raised);
    }

    [Fact]
    public void SpeechStoreKeepsFewClipsAndRecognisesWav()
    {
        var now = DateTimeOffset.UnixEpoch;
        var store = new SpeechStore(() => now);
        var wav = new byte[64]; "RIFF"u8.CopyTo(wav);
        var first = store.Add(wav);
        Assert.NotNull(store.Get(first));
        for (var i = 0; i < 10; i++) { now += TimeSpan.FromSeconds(1); store.Add(wav); }
        Assert.Null(store.Get(first));                           // самые старые вытесняются
        Assert.True(SpeechStore.LooksLikeWav(wav));
        Assert.False(SpeechStore.LooksLikeWav(new byte[64]));
        now += TimeSpan.FromMinutes(6);
        var last = store.Add(wav);
        Assert.NotNull(store.Get(last));
    }

    [Fact]
    public void AcknowledgeClearsPendingAndNotifies()
    {
        var alerts = new AlertService();
        var acknowledged = 0;
        alerts.Acknowledged += () => acknowledged++;
        alerts.Raise(AlertLevels.Info, "Обновление", "доступно");
        Assert.Equal(0, alerts.Pending);                       // информационные подтверждения не требуют
        alerts.Raise(AlertLevels.Warning, "Напоминание", "вода");
        alerts.Raise(AlertLevels.Critical, "Перегрев", "93");
        Assert.Equal(2, alerts.Pending);
        alerts.Acknowledge();
        Assert.Equal(0, alerts.Pending);
        Assert.Equal(1, acknowledged);
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(1, 3)]
    [InlineData(2, 6)]
    [InlineData(3, 12)]
    [InlineData(4, 24)]
    [InlineData(5, 48)]
    [InlineData(6, 60)]
    [InlineData(500, 60)]
    public void ReconnectPauseGrowsAndStopsAtAMinute(int failures, int seconds) => Assert.Equal(TimeSpan.FromSeconds(seconds), ReconnectBackoff.Delay(failures));

    [Fact]
    public void DisabledCategoriesDoNotAlert()
    {
        var alerts = new AlertService();
        var raised = new List<AlertItem>();
        alerts.Raised += raised.Add;
        var config = new DeckPanel.Core.Models.AlertsConfig { Memory = false, Overheat = true, Disk = false };
        var rules = new MetricAlerts(alerts, () => config);
        for (var i = 0; i < 20; i++) rules.Evaluate(Sample((MetricCatalog.RamLoad, 97), (MetricCatalog.DiskUsedPrefix + "C", 99)));
        Assert.Empty(raised);                                    // память и диск выключены

        config.Memory = true;
        for (var i = 0; i < 12; i++) rules.Evaluate(Sample((MetricCatalog.RamLoad, 97)));
        Assert.Single(raised);
        Assert.Equal("Мало оперативной памяти", raised[0].Title);
    }

    [Fact]
    public void MemoryAlertsAreOffByDefault() => Assert.False(new DeckPanel.Core.Models.AlertsConfig().Memory);
}
