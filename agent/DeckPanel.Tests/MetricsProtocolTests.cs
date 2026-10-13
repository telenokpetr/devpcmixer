using System.Text.Json;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Protocol;

namespace DeckPanel.Tests;

public class MetricsProtocolTests
{
    [Fact]
    public void Catalog_ids_are_unique_and_have_units()
    {
        var ids = MetricCatalog.Fixed.Select(m => m.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(MetricCatalog.Fixed, m =>
        {
            Assert.False(string.IsNullOrWhiteSpace(m.Label));
            Assert.False(string.IsNullOrWhiteSpace(m.Unit));
        });
    }

    [Fact]
    public void Disk_used_metric_uses_prefix_and_drive_letter()
    {
        var def = MetricCatalog.DiskUsed("D");

        Assert.Equal("disk.used.D", def.Id);
        Assert.StartsWith(MetricCatalog.DiskUsedPrefix, def.Id);
        Assert.Equal(100, def.Max);
    }

    [Fact]
    public void Metrics_message_serializes_values_and_unavailable_sensors()
    {
        var msg = new MetricsMessage(
            1234,
            new Dictionary<string, double?> { [MetricCatalog.CpuLoad] = 12.5, [MetricCatalog.CpuTemp] = null },
            new[] { 10.0, 20.0 });

        var json = ProtocolJson.Serialize(msg);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("metrics", root.GetProperty("type").GetString());
        Assert.Equal(1234, root.GetProperty("t").GetInt64());
        Assert.Equal(12.5, root.GetProperty("v").GetProperty("cpu.load").GetDouble());
        // недоступный датчик: либо null, либо ключ отсутствует. Панель трактует оба случая одинаково
        var v = root.GetProperty("v");
        Assert.True(!v.TryGetProperty("cpu.temp", out var temp) || temp.ValueKind == JsonValueKind.Null);
        Assert.Equal(2, root.GetProperty("cores").GetArrayLength());
    }

    [Fact]
    public void Metrics_info_message_carries_hardware_catalog_and_warnings()
    {
        var info = new HardwareInfo("CPU", 6, null, 24, new[] { new DriveInfoDto("C", "OS", 476.9) });
        var catalog = MetricCatalog.Fixed.Concat(new[] { MetricCatalog.DiskUsed("C") }).ToList();

        var json = ProtocolJson.Serialize(new MetricsInfoMessage(info, catalog, new[] { "w" }));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("metrics_info", root.GetProperty("type").GetString());
        Assert.Equal("CPU", root.GetProperty("hardware").GetProperty("cpuName").GetString());
        Assert.False(root.GetProperty("hardware").TryGetProperty("gpuName", out _)); // null не пишется
        Assert.Equal("C", root.GetProperty("hardware").GetProperty("drives")[0].GetProperty("letter").GetString());
        Assert.Equal(catalog.Count, root.GetProperty("catalog").GetArrayLength());
        Assert.Equal("w", root.GetProperty("warnings")[0].GetString());
    }
}
