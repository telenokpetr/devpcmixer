using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using DeckPanel.Core.Metrics;
using LibreHardwareMonitor.Hardware;

namespace DeckPanel.Agent.Metrics;

/// <summary>
/// Источник метрик на LibreHardwareMonitorLib. Часть датчиков (температура и мощность CPU, иногда частоты)
/// читается через драйвер и требует прав администратора. Без них эти значения приходят как null.
/// </summary>
public sealed partial class LhmMetricsSource : IMetricsSource
{
    private readonly Computer _computer;
    private readonly UpdateVisitor _visitor = new();
    private readonly bool _isAdmin;
    private readonly object _lock = new();
    private readonly DiskPerfCounters _diskPerf = new();
    private HashSet<string> _netAllowed = new(StringComparer.OrdinalIgnoreCase);
    private int _netRefreshCountdown;
    private bool _cpuTempSeen;
    private bool _sampled;
    private readonly string? _openError;

    // Нагрузка называется "CPU Core #1", а частота "Core #1" и "Core #1 (Effective)": префикс зависит от типа датчика.
    [GeneratedRegex(@"^CPU Core #(\d+)$")]
    private static partial Regex CoreName();

    [GeneratedRegex(@"^(?:CPU )?Core #\d+$")]
    private static partial Regex CoreClockName();

    [GeneratedRegex(@"^(?:CPU )?Core #\d+ \(Effective\)$")]
    private static partial Regex CoreEffectiveClockName();

    private static readonly string[] CpuTempPriority =
        { "CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "Core Max", "Core Average", "CPU Total" };

    private static readonly string[] VirtualNicMarkers =
        { "virtual", "vmware", "vethernet", "hyper-v", "loopback", "wsl", "bluetooth", "tap-", "tunnel", "pseudo", "vpn", "wireguard", "docker" };

    public LhmMetricsSource()
    {
        _isAdmin = Elevation.IsAdministrator();
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsStorageEnabled = true,
            IsNetworkEnabled = true,
        };
        try { _computer.Open(); }
        catch (Exception ex)
        {
            // Нет драйвера или оборудование не поддерживается: работаем на запасных источниках (RAM, диски, сеть).
            _openError = ex.Message;
        }
    }

    public IReadOnlyList<string> Warnings
    {
        get
        {
            var list = new List<string>();
            if (_openError is not null)
                list.Add($"Датчики оборудования недоступны: {_openError}");
            if (!_isAdmin)
                list.Add("Агент запущен без прав администратора: температура и мощность CPU могут быть недоступны. Запустите агент от администратора из меню трея.");
            else if (_sampled && !_cpuTempSeen)
                list.Add("Температура CPU недоступна. Для процессоров AMD и новых Intel может понадобиться драйвер PawnIO.");
            return list;
        }
    }

    public HardwareInfo GetInfo()
    {
        lock (_lock)
        {
            string? cpuName = null, gpuName = null;
            var cores = 0;
            foreach (var hw in _computer.Hardware)
            {
                if (hw.HardwareType == HardwareType.Cpu)
                {
                    cpuName ??= hw.Name;
                    cores = Math.Max(cores, hw.Sensors.Count(s => s.SensorType == SensorType.Load && CoreName().IsMatch(s.Name)));
                }
                else if (IsGpu(hw) && (gpuName is null || hw.HardwareType != HardwareType.GpuIntel))
                {
                    gpuName = hw.Name;
                }
            }

            var drives = ReadDrives()
                .Select(d => new DriveInfoDto(d.Letter, d.Label, Math.Round(d.TotalBytes / 1073741824.0, 1)))
                .ToList();

            var ramGb = Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0, 1);
            return new HardwareInfo(cpuName, cores > 0 ? cores : Environment.ProcessorCount, gpuName, ramGb, drives);
        }
    }

    public MetricsSample Sample()
    {
        lock (_lock)
        {
            _computer.Accept(_visitor);
            if (_netRefreshCountdown-- <= 0)
            {
                _netAllowed = AllowedNics();
                _netRefreshCountdown = 10;
            }

            var v = new Dictionary<string, double?>();
            var coreLoads = new SortedDictionary<int, double>();

            // CPU
            var cpu = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
            if (cpu is not null)
            {
                var sensors = Flatten(cpu).ToList();
                v[MetricCatalog.CpuLoad] = Val(sensors, SensorType.Load, "CPU Total");
                // Без прав администратора и драйвера библиотека отдаёт 0 вместо null. Для температуры и мощности это не бывает правдой.
                v[MetricCatalog.CpuTemp] = PositiveOrNull(CpuTemperature(sensors));
                v[MetricCatalog.CpuPower] = PositiveOrNull(PackagePower(sensors));

                var clocks = new List<double>();
                var effective = new List<double>();
                foreach (var s in sensors)
                {
                    if (s.Value is not { } val || float.IsNaN(val)) continue;
                    if (s.SensorType == SensorType.Load)
                    {
                        var m = CoreName().Match(s.Name);
                        if (m.Success) coreLoads[int.Parse(m.Groups[1].Value)] = Math.Round(val, 1);
                    }
                    else if (s.SensorType == SensorType.Clock && val > 0)
                    {
                        if (CoreClockName().IsMatch(s.Name)) clocks.Add(val);
                        else if (CoreEffectiveClockName().IsMatch(s.Name)) effective.Add(val);
                    }
                }
                // Обычная частота ядер важнее эффективной (та учитывает простой ядер и почти всегда ниже).
                var clockSource = clocks.Count > 0 ? clocks : effective;
                v[MetricCatalog.CpuClock] = clockSource.Count > 0 ? Math.Round(clockSource.Average()) : null;
                _cpuTempSeen |= v[MetricCatalog.CpuTemp] is not null;
            }

            // GPU: дискретная важнее встроенной
            var gpu = _computer.Hardware.Where(IsGpu).OrderBy(h => h.HardwareType == HardwareType.GpuIntel ? 1 : 0).FirstOrDefault();
            if (gpu is not null)
            {
                var sensors = Flatten(gpu).ToList();
                v[MetricCatalog.GpuLoad] = Val(sensors, SensorType.Load, "GPU Core");
                v[MetricCatalog.GpuTemp] = Val(sensors, SensorType.Temperature, "GPU Core")
                                           ?? sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value is not null)
                                               .Select(s => (double?)Math.Round(s.Value!.Value, 1)).FirstOrDefault();
                v[MetricCatalog.GpuPower] = sensors.Where(s => s.SensorType == SensorType.Power && s.Value is not null)
                    .OrderBy(s => s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .Select(s => (double?)Math.Round(s.Value!.Value, 1)).FirstOrDefault();
                v[MetricCatalog.GpuClock] = Val(sensors, SensorType.Clock, "GPU Core", digits: 0);
                v[MetricCatalog.GpuMemLoad] = Val(sensors, SensorType.Load, "GPU Memory") ?? GpuMemoryPercent(sensors);
            }

            // RAM
            // В LibreHardwareMonitor две записи памяти: физическая (/ram) и виртуальная (/vram). Нужна физическая.
            var mem = _computer.Hardware.Where(h => h.HardwareType == HardwareType.Memory)
                .OrderBy(h => h.Identifier.ToString() == "/ram" ? 0 : 1).FirstOrDefault();
            if (mem is not null)
            {
                var sensors = Flatten(mem).ToList();
                v[MetricCatalog.RamLoad] = Val(sensors, SensorType.Load, "Memory");
                v[MetricCatalog.RamUsed] = Val(sensors, SensorType.Data, "Memory Used", digits: 2);
            }

            if (v.GetValueOrDefault(MetricCatalog.RamLoad) is null)
            {
                var gc = GC.GetGCMemoryInfo();
                if (gc.TotalAvailableMemoryBytes > 0)
                {
                    v[MetricCatalog.RamLoad] = Math.Round(gc.MemoryLoadBytes * 100.0 / gc.TotalAvailableMemoryBytes, 1);
                    v[MetricCatalog.RamUsed] = Math.Round(gc.MemoryLoadBytes / 1073741824.0, 2);
                }
            }

            // Диски: активность и скорость из LHM, заполненность из DriveInfo
            double? activity = null, read = null, write = null, diskTemp = null;
            foreach (var hw in _computer.Hardware.Where(h => h.HardwareType == HardwareType.Storage))
            {
                foreach (var s in Flatten(hw))
                {
                    if (s.Value is not { } val || float.IsNaN(val)) continue;
                    if (s.SensorType == SensorType.Load && s.Name == "Total Activity") activity = Math.Max(activity ?? 0, val);
                    else if (s.SensorType == SensorType.Throughput && s.Name == "Read Rate") read = (read ?? 0) + val;
                    else if (s.SensorType == SensorType.Throughput && s.Name == "Write Rate") write = (write ?? 0) + val;
                    // Показываем самый горячий доступный датчик накопителей; отсутствие датчика остаётся null.
                    else if (s.SensorType == SensorType.Temperature && float.IsFinite(val) && val > 0)
                        diskTemp = diskTemp is null ? val : Math.Max(diskTemp.Value, val);
                }
            }
            // Счётчики Windows работают без прав администратора; LHM без них отдаёт нули, поэтому счётчики главнее
            if (_diskPerf.Read() is { } perf)
                (activity, read, write) = (perf.Activity, perf.Read, perf.Write);
            v[MetricCatalog.DiskActivity] = activity is null ? null : Math.Round(activity.Value, 1);
            v[MetricCatalog.DiskTemp] = diskTemp is null ? null : Math.Round(diskTemp.Value, 1);
            v[MetricCatalog.DiskRead] = read is null ? null : Math.Round(read.Value);
            v[MetricCatalog.DiskWrite] = write is null ? null : Math.Round(write.Value);
            foreach (var d in ReadDrives())
                v[MetricCatalog.DiskUsedPrefix + d.Letter] = d.TotalBytes > 0
                    ? Math.Round((d.TotalBytes - d.FreeBytes) * 100.0 / d.TotalBytes, 1) : null;

            // Сеть: сумма по физическим адаптерам, которые сейчас Up
            double? down = null, up = null;
            foreach (var hw in _computer.Hardware.Where(h => h.HardwareType == HardwareType.Network))
            {
                var id = hw.Identifier.ToString();
                if (!_netAllowed.Any(nic => id.Contains(nic, StringComparison.OrdinalIgnoreCase))) continue;
                foreach (var s in hw.Sensors)
                {
                    if (s.SensorType != SensorType.Throughput || s.Value is not { } val || float.IsNaN(val)) continue;
                    if (s.Name == "Download Speed") down = (down ?? 0) + val;
                    else if (s.Name == "Upload Speed") up = (up ?? 0) + val;
                }
            }
            v[MetricCatalog.NetDown] = down is null ? null : Math.Round(down.Value);
            v[MetricCatalog.NetUp] = up is null ? null : Math.Round(up.Value);

            _sampled = true;
            return new MetricsSample(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), v, coreLoads.Values.ToList());
        }
    }

    /// <summary>Все датчики LibreHardwareMonitor текстом. Для диагностики: DeckPanel.Agent.exe --dump-sensors.</summary>
    public IEnumerable<string> DumpSensors()
    {
        lock (_lock)
        {
            _computer.Accept(_visitor);
            Thread.Sleep(1200); // скоростные датчики считаются по разнице двух замеров
            _computer.Accept(_visitor);
            foreach (var hw in _computer.Hardware)
                foreach (var line in DumpHardware(hw, 0)) yield return line;
        }
    }

    private static IEnumerable<string> DumpHardware(IHardware hw, int depth)
    {
        var pad = new string(' ', depth * 2);
        yield return $"{pad}[{hw.HardwareType}] {hw.Name}  ({hw.Identifier})";
        foreach (var s in hw.Sensors.OrderBy(s => s.SensorType).ThenBy(s => s.Name))
            yield return $"{pad}  {s.SensorType,-12} {s.Name,-34} {(s.Value is { } v ? v.ToString("0.##") : "null")}";
        foreach (var sub in hw.SubHardware)
            foreach (var line in DumpHardware(sub, depth + 1)) yield return line;
    }

    private static double? CpuTemperature(List<ISensor> sensors)
    {
        var temps = sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value is { } v && !float.IsNaN(v)).ToList();
        foreach (var name in CpuTempPriority)
        {
            var hit = temps.FirstOrDefault(s => s.Name == name);
            if (hit is not null) return Math.Round(hit.Value!.Value, 1);
        }
        return temps.Count > 0 ? Math.Round(temps.Max(s => s.Value!.Value), 1) : null;
    }

    private static double? PositiveOrNull(double? v) => v is > 0 ? v : null;

    private static double? PackagePower(List<ISensor> sensors) =>
        sensors.Where(s => s.SensorType == SensorType.Power && s.Value is { } v && !float.IsNaN(v))
            .OrderBy(s => s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .Select(s => (double?)Math.Round(s.Value!.Value, 1)).FirstOrDefault();

    private static double? GpuMemoryPercent(List<ISensor> sensors)
    {
        var used = Val(sensors, SensorType.SmallData, "GPU Memory Used");
        var total = Val(sensors, SensorType.SmallData, "GPU Memory Total");
        return used is { } u && total is { } t && t > 0 ? Math.Round(u * 100 / t, 1) : null;
    }

    private static double? Val(IEnumerable<ISensor> sensors, SensorType type, string name, int digits = 1)
    {
        var s = sensors.FirstOrDefault(x => x.SensorType == type && x.Name == name);
        return s?.Value is { } v && !float.IsNaN(v) ? Math.Round(v, digits) : null;
    }

    private static IEnumerable<ISensor> Flatten(IHardware hw)
    {
        foreach (var s in hw.Sensors) yield return s;
        foreach (var sub in hw.SubHardware)
            foreach (var s in Flatten(sub)) yield return s;
    }

    private static bool IsGpu(IHardware h) =>
        h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;

    private static HashSet<string> AllowedNics()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var text = (nic.Name + " " + nic.Description).ToLowerInvariant();
                if (VirtualNicMarkers.Any(text.Contains)) continue;
                ids.Add(nic.Id.Trim('{', '}')); // LHM кодирует фигурные скобки в идентификаторе как %7B и %7D
            }
        }
        catch (NetworkInformationException) { }
        return ids;
    }

    private sealed record DriveSnapshot(string Letter, string Label, long TotalBytes, long FreeBytes);

    private static List<DriveSnapshot> ReadDrives()
    {
        var list = new List<DriveSnapshot>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                list.Add(new DriveSnapshot(d.Name[..1].ToUpperInvariant(), d.VolumeLabel, d.TotalSize, d.AvailableFreeSpace));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return list;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _diskPerf.Dispose();
            _computer.Close();
        }
    }

    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);

        public void VisitHardware(IHardware hardware)
        {
            hardware.Update();
            foreach (var sub in hardware.SubHardware) sub.Accept(this);
        }

        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }
}
