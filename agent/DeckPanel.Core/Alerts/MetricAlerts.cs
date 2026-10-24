using DeckPanel.Core.Metrics;

namespace DeckPanel.Core.Alerts;

/// <summary>Правила предупреждений по показателям ПК: перегрев, нехватка памяти и места на диске. Порог должен продержаться несколько отсчётов подряд.</summary>
public sealed class MetricAlerts(AlertService alerts, Func<DeckPanel.Core.Models.AlertsConfig>? config = null)
{
    private readonly Dictionary<string, int> _streak = new();

    private sealed record Rule(string Metric, double Limit, int Samples, string Level, string Key, string Title, Func<double, string> Text, TimeSpan Cooldown);

    private static readonly Rule[] Rules =
    {
        new(MetricCatalog.CpuTemp, 90, 3, AlertLevels.Critical, "cpu.hot", "Перегрев процессора", v => $"Температура CPU {v:0}°C.", TimeSpan.FromMinutes(15)),
        new(MetricCatalog.GpuTemp, 88, 3, AlertLevels.Critical, "gpu.hot", "Перегрев видеокарты", v => $"Температура GPU {v:0}°C.", TimeSpan.FromMinutes(15)),
        new(MetricCatalog.RamLoad, 95, 10, AlertLevels.Warning, "ram.full", "Мало оперативной памяти", v => $"Занято {v:0}% памяти.", TimeSpan.FromMinutes(30)),
        new(MetricCatalog.DiskUsedPrefix + "C", 95, 1, AlertLevels.Warning, "disk.full", "Диск C почти заполнен", v => $"Занято {v:0}%.", TimeSpan.FromHours(6)),
    };

    private static bool Enabled(DeckPanel.Core.Models.AlertsConfig c, string key) => key switch
    {
        "cpu.hot" or "gpu.hot" => c.Overheat,
        "ram.full" => c.Memory,
        "disk.full" => c.Disk,
        _ => true,
    };

    public void Evaluate(MetricsSample sample)
    {
        var settings = config?.Invoke() ?? new DeckPanel.Core.Models.AlertsConfig { Memory = true };
        foreach (var rule in Rules)
        {
            if (!Enabled(settings, rule.Key)) { _streak[rule.Key] = 0; continue; }
            var hot = sample.Values.TryGetValue(rule.Metric, out var v) && v is { } value && value >= rule.Limit;
            var count = hot ? _streak.GetValueOrDefault(rule.Key) + 1 : 0;
            _streak[rule.Key] = count;
            if (hot && count >= rule.Samples) alerts.Raise(rule.Level, rule.Title, rule.Text(v!.Value), rule.Key, rule.Cooldown);
        }
    }
}
