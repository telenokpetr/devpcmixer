namespace DeckPanel.Core.Metrics;

/// <summary>Статические сведения об оборудовании. Меняются редко, шлются панели один раз при подписке.</summary>
public sealed record HardwareInfo(
    string? CpuName,
    int CpuCores,
    string? GpuName,
    double RamTotalGb,
    IReadOnlyList<DriveInfoDto> Drives);

public sealed record DriveInfoDto(string Letter, string Label, double TotalGb);

/// <summary>
/// Один замер. Значения null означают «датчик недоступен» (нет драйвера, нет прав администратора,
/// нет такого оборудования). Панель показывает для них прочерк.
/// </summary>
public sealed record MetricsSample(
    long Timestamp,
    IReadOnlyDictionary<string, double?> Values,
    IReadOnlyList<double> CoreLoads);

/// <summary>Источник метрик. Реализация под Windows живёт в агенте (LibreHardwareMonitor).</summary>
public interface IMetricsSource : IDisposable
{
    HardwareInfo GetInfo();

    /// <summary>Снять показания. Вызывается из одного потока, не чаще раза в интервал опроса.</summary>
    MetricsSample Sample();

    /// <summary>Подсказка для панели, например что часть датчиков требует прав администратора.</summary>
    IReadOnlyList<string> Warnings { get; }
}
