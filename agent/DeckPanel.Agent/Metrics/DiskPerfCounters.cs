using System.Diagnostics;

namespace DeckPanel.Agent.Metrics;

/// <summary>
/// Запасной источник дисковых метрик на счётчиках производительности Windows. Работает без прав администратора,
/// в отличие от LibreHardwareMonitor, который без повышения прав не видит накопители.
/// </summary>
internal sealed class DiskPerfCounters : IDisposable
{
    private PerformanceCounter? _activity;
    private PerformanceCounter? _read;
    private PerformanceCounter? _write;
    private bool _failed;

    public bool IsAvailable => !_failed;

    /// <summary>Возвращает (активность %, чтение Б/с, запись Б/с) или null, если счётчики недоступны.</summary>
    public (double Activity, double Read, double Write)? Read()
    {
        if (_failed) return null;
        try
        {
            _activity ??= new PerformanceCounter("PhysicalDisk", "% Disk Time", "_Total", readOnly: true);
            _read ??= new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", "_Total", readOnly: true);
            _write ??= new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", "_Total", readOnly: true);
            // % Disk Time может превышать 100 на массивах и NVMe с глубокой очередью
            return (Math.Min(100, _activity.NextValue()), _read.NextValue(), _write.NextValue());
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            _failed = true; // не пытаемся каждую секунду, если счётчики сломаны или отключены
            return null;
        }
    }

    public void Dispose()
    {
        _activity?.Dispose();
        _read?.Dispose();
        _write?.Dispose();
    }
}
