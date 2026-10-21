namespace DeckPanel.Core.Metrics;

public enum MetricGroup { Cpu, Gpu, Memory, Network, Disk }

/// <summary>
/// Описание метрики для панели: идентификатор, подпись, единица и верхняя граница шкалы.
/// Единственный источник правды: панель получает каталог в сообщении metrics_info.
/// </summary>
public sealed record MetricDef(string Id, string Label, string Unit, MetricGroup Group, double? Max = null);

public static class MetricCatalog
{
    public const string CpuLoad = "cpu.load";
    public const string CpuTemp = "cpu.temp";
    public const string CpuPower = "cpu.power";
    public const string CpuClock = "cpu.clock";
    public const string GpuLoad = "gpu.load";
    public const string GpuTemp = "gpu.temp";
    public const string GpuPower = "gpu.power";
    public const string GpuClock = "gpu.clock";
    public const string GpuMemLoad = "gpu.mem";
    public const string RamLoad = "ram.load";
    public const string RamUsed = "ram.used";
    public const string NetDown = "net.down";
    public const string NetUp = "net.up";
    public const string DiskActivity = "disk.activity";
    public const string DiskTemp = "disk.temp";
    public const string DiskRead = "disk.read";
    public const string DiskWrite = "disk.write";

    /// <summary>Префикс метрик занятости дисков: disk.used.C, disk.used.D.</summary>
    public const string DiskUsedPrefix = "disk.used.";

    public static readonly IReadOnlyList<MetricDef> Fixed = new MetricDef[]
    {
        new(CpuLoad, "CPU", "%", MetricGroup.Cpu, 100),
        new(CpuTemp, "Температура CPU", "°C", MetricGroup.Cpu, 100),
        new(CpuPower, "Мощность CPU", "Вт", MetricGroup.Cpu),
        new(CpuClock, "Частота CPU", "МГц", MetricGroup.Cpu),
        new(GpuLoad, "GPU", "%", MetricGroup.Gpu, 100),
        new(GpuTemp, "Температура GPU", "°C", MetricGroup.Gpu, 100),
        new(GpuPower, "Мощность GPU", "Вт", MetricGroup.Gpu),
        new(GpuClock, "Частота GPU", "МГц", MetricGroup.Gpu),
        new(GpuMemLoad, "Видеопамять", "%", MetricGroup.Gpu, 100),
        new(RamLoad, "RAM", "%", MetricGroup.Memory, 100),
        new(RamUsed, "RAM занято", "ГБ", MetricGroup.Memory),
        new(NetDown, "Загрузка", "Б/с", MetricGroup.Network),
        new(NetUp, "Отдача", "Б/с", MetricGroup.Network),
        new(DiskActivity, "Диск", "%", MetricGroup.Disk, 100),
        new(DiskTemp, "Температура диска", "°C", MetricGroup.Disk, 100),
        new(DiskRead, "Чтение", "Б/с", MetricGroup.Disk),
        new(DiskWrite, "Запись", "Б/с", MetricGroup.Disk),
    };

    public static MetricDef DiskUsed(string letter) =>
        new(DiskUsedPrefix + letter, $"Диск {letter}:", "%", MetricGroup.Disk, 100);
}
