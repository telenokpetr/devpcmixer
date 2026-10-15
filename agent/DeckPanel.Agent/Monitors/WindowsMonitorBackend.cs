using System.Management;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text.Json;
using DeckPanel.Core.Monitors;

namespace DeckPanel.Agent.Monitors;

/// <summary>
/// Реализация бэкенда мониторов под Windows:
/// - DDC/CI через dxva2.dll (яркость, контраст, переключение входов VCP 0x60).
/// - Ноутбучные встроенные матрицы через WMI (root\wmi: WmiMonitorBrightness).
/// - Топологии и профили дисплеев через CCD API user32.dll (SetDisplayConfig, QueryDisplayConfig).
/// </summary>
public sealed class WindowsMonitorBackend : IMonitorBackend
{
    private static readonly IReadOnlyList<MonitorInputDef> DefaultInputs = new[]
    {
        new MonitorInputDef(15, "DisplayPort 1"),
        new MonitorInputDef(16, "DisplayPort 2"),
        new MonitorInputDef(17, "HDMI 1"),
        new MonitorInputDef(18, "HDMI 2"),
        new MonitorInputDef(27, "USB-C"),
        new MonitorInputDef(1, "VGA / D-Sub"),
        new MonitorInputDef(3, "DVI"),
    };

    #region Win32 P/Invoke

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left, top, right, bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorContrast(IntPtr hMonitor, out uint pdwMinimumContrast, out uint pdwCurrentContrast, out uint pdwMaximumContrast);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetMonitorContrast(IntPtr hMonitor, uint dwNewContrast);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte bVCPCode, out uint pvct, out uint pdwCurrentValue, out uint pdwMaximumValue);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetVCPFeature(IntPtr hMonitor, byte bVCPCode, uint dwNewValue);

    // CCD API
    private const uint SDC_TOPOLOGY_INTERNAL = 0x00000001;
    private const uint SDC_TOPOLOGY_CLONE    = 0x00000002;
    private const uint SDC_TOPOLOGY_EXTEND   = 0x00000004;
    private const uint SDC_TOPOLOGY_EXTERNAL = 0x00000008;

    private const uint SDC_APPLY = 0x00000080;
    private const uint SDC_VALIDATE = 0x00000040;
    private const uint SDC_SAVE_TO_DATABASE = 0x00000200;
    private const uint SDC_ALLOW_CHANGES = 0x00000400;
    private const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x00000020;

    private const uint QDC_DATABASE_CURRENT = 0x00000004;

    private const int ERROR_SUCCESS = 0;

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(
        uint flags,
        ref uint numPathArrayElements,
        IntPtr pathInfoArray,
        ref uint numModeInfoArrayElements,
        IntPtr modeInfoArray,
        out uint currentTopologyId);

    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(
        uint numPathArrayElements,
        IntPtr pathArray,
        uint numModeInfoArrayElements,
        IntPtr modeArray,
        uint flags);

    #endregion

    private sealed record PhysicalHandle(IntPtr HPhysical, string DeviceName, string MonitorId);

    private readonly HashSet<string> _internalIds = new();

    public IReadOnlyList<DisplayMonitor> GetMonitors(bool readDdc)
    {
        var result = new List<DisplayMonitor>();
        // Запрос яркости встроенной матрицы через WMI на части систем отвечает минутами, поэтому только при полном чтении
        var wmi = readDdc ? TryGetWmiBrightness() : null;
        if (readDdc) _internalIds.Clear();

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (!GetMonitorInfo(hMon, ref mi)) return true;

            var deviceName = mi.szDevice;
            var (friendlyName, deviceId) = GetMonitorDeviceInfo(deviceName);
            var edidName = EdidNameFor(deviceId);
            var modelCode = ModelCodeOf(deviceId);
            var displayName = !string.IsNullOrWhiteSpace(edidName) ? edidName : friendlyName;

            uint count = 0;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count) || count == 0)
            {
                // dxva2 не отдал физических мониторов: встроенная матрица ноутбука может управляться только через WMI
                if (wmi is { } w && IsInternalPanel(modelCode, w.ModelCode))
                {
                    var internalId = $"{deviceName}_internal";
                    _internalIds.Add(internalId);
                    result.Add(new DisplayMonitor(
                        Id: internalId,
                        Name: string.IsNullOrWhiteSpace(displayName) ? "Встроенный экран" : displayName!,
                        IsInternal: true,
                        Brightness: w.Value,
                        Contrast: null,
                        SupportedCapabilities: new[] { MonitorCapabilities.Brightness },
                        Inputs: Array.Empty<MonitorInputDef>(),
                        ActiveInput: null,
                        IsOnline: true,
                        Device: deviceName,
                        X: mi.rcMonitor.left, Y: mi.rcMonitor.top,
                        Width: mi.rcMonitor.right - mi.rcMonitor.left, Height: mi.rcMonitor.bottom - mi.rcMonitor.top,
                        IsPrimary: (mi.dwFlags & 1) != 0));
                }
                return true;
            }

            var physical = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, physical)) return true;
            try
            {
                for (var i = 0; i < count; i++)
                {
                    var hPhys = physical[i].hPhysicalMonitor;
                    var monId = !string.IsNullOrEmpty(deviceId) ? $"{deviceId}_{i}" : $"{deviceName}_{i}";
                    var name = !string.IsNullOrWhiteSpace(displayName) ? displayName! : physical[i].szPhysicalMonitorDescription;
                    if (string.IsNullOrWhiteSpace(name)) name = $"Монитор {result.Count + 1}";

                    int? brightness = null, contrast = null, activeInput = null;
                    var caps = new List<string>();
                    var isInternal = false;

                    if (readDdc)
                    {
                        // яркость и контраст в процентах от реального диапазона монитора, а не «сырое» число
                        if (GetMonitorBrightness(hPhys, out var minB, out var curB, out var maxB) && maxB > minB)
                        {
                            brightness = ToPercent(minB, curB, maxB);
                            caps.Add(MonitorCapabilities.Brightness);
                        }
                        if (GetMonitorContrast(hPhys, out var minC, out var curC, out var maxC) && maxC > minC)
                        {
                            contrast = ToPercent(minC, curC, maxC);
                            caps.Add(MonitorCapabilities.Contrast);
                        }
                        if (GetVCPFeatureAndVCPFeatureReply(hPhys, 0x60, out _, out var curInput, out _))
                        {
                            activeInput = (int)curInput;
                            caps.Add(MonitorCapabilities.Input);
                        }

                        // Яркость WMI относится только к встроенной матрице. Раньше её получал любой монитор без DDC,
                        // в том числе внешний телевизор. Теперь только тот, чей код модели совпал с кодом WMI.
                        if (brightness is null && wmi is { } w2 && IsInternalPanel(modelCode, w2.ModelCode))
                        {
                            brightness = w2.Value;
                            caps.Add(MonitorCapabilities.Brightness);
                            isInternal = true;
                            _internalIds.Add(monId);
                        }
                    }

                    result.Add(new DisplayMonitor(
                        Id: monId,
                        Name: name,
                        IsInternal: isInternal,
                        Brightness: brightness,
                        Contrast: contrast,
                        SupportedCapabilities: caps,
                        Inputs: caps.Contains(MonitorCapabilities.Input) ? DefaultInputs : Array.Empty<MonitorInputDef>(),
                        ActiveInput: activeInput,
                        IsOnline: true,
                        Device: deviceName,
                        X: mi.rcMonitor.left, Y: mi.rcMonitor.top,
                        Width: mi.rcMonitor.right - mi.rcMonitor.left, Height: mi.rcMonitor.bottom - mi.rcMonitor.top,
                        IsPrimary: (mi.dwFlags & 1) != 0));
                }
            }
            finally
            {
                DestroyPhysicalMonitors(count, physical);
            }
            return true;
        }, IntPtr.Zero);

        return DisambiguateNames(result);
    }

    /// <summary>Одинаковые имена (два одинаковых монитора) получают суффикс, чтобы их можно было различить в панели.</summary>
    private static List<DisplayMonitor> DisambiguateNames(List<DisplayMonitor> monitors)
    {
        var duplicated = monitors.GroupBy(m => m.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        if (duplicated.Count == 0) return monitors;
        var n = new Dictionary<string, int>();
        return monitors.Select(m =>
        {
            if (!duplicated.Contains(m.Name)) return m;
            n[m.Name] = n.GetValueOrDefault(m.Name) + 1;
            return m with { Name = $"{m.Name} ({n[m.Name]})" };
        }).ToList();
    }

    private static int ToPercent(uint min, uint cur, uint max)
    {
        var clamped = Math.Clamp(cur, min, max);
        return (int)Math.Round((clamped - min) * 100.0 / (max - min));
    }

    private static uint FromPercent(int percent, uint min, uint max) =>
        (uint)(min + Math.Round(Math.Clamp(percent, 0, 100) * (max - min) / 100.0));

    public bool SetBrightness(string monitorId, int brightness)
    {
        brightness = Math.Clamp(brightness, 0, 100);

        // Встроенная матрица ноутбука управляется только через WMI
        if (_internalIds.Contains(monitorId) || monitorId.EndsWith("_internal", StringComparison.Ordinal))
            return TrySetWmiBrightness(brightness);

        // Для внешних мониторов WMI не запасной вариант: он менял бы яркость встроенной матрицы, а не выбранного монитора
        var success = false;
        WithPhysicalMonitor(monitorId, hPhys =>
        {
            if (!GetMonitorBrightness(hPhys, out var min, out _, out var max) || max <= min) return;
            if (SetMonitorBrightness(hPhys, FromPercent(brightness, min, max))) success = true;
        });
        return success;
    }

    public bool SetContrast(string monitorId, int contrast)
    {
        contrast = Math.Clamp(contrast, 0, 100);
        var success = false;
        WithPhysicalMonitor(monitorId, hPhys =>
        {
            if (!GetMonitorContrast(hPhys, out var min, out _, out var max) || max <= min) return;
            if (SetMonitorContrast(hPhys, FromPercent(contrast, min, max))) success = true;
        });
        return success;
    }

    public bool SetInput(string monitorId, int inputCode)
    {
        var success = false;
        WithPhysicalMonitor(monitorId, hPhys =>
        {
            if (SetVCPFeature(hPhys, 0x60, (uint)inputCode)) success = true;
        });
        return success;
    }

    public string? GetCurrentTopology()
    {
        uint paths = 0, modes = 0;
        if (GetDisplayConfigBufferSizes(QDC_DATABASE_CURRENT, out paths, out modes) != ERROR_SUCCESS || paths == 0)
            return null;

        var pathPtr = Marshal.AllocHGlobal((int)(paths * 72));
        var modePtr = Marshal.AllocHGlobal((int)(modes * 64));
        try
        {
            uint topologyId;
            var res = QueryDisplayConfig(QDC_DATABASE_CURRENT, ref paths, pathPtr, ref modes, modePtr, out topologyId);
            if (res != ERROR_SUCCESS) return null;

            return topologyId switch
            {
                SDC_TOPOLOGY_INTERNAL => DisplayTopologies.Internal,
                SDC_TOPOLOGY_CLONE => DisplayTopologies.Clone,
                SDC_TOPOLOGY_EXTEND => DisplayTopologies.Extend,
                SDC_TOPOLOGY_EXTERNAL => DisplayTopologies.External,
                _ => null
            };
        }
        finally
        {
            Marshal.FreeHGlobal(pathPtr);
            Marshal.FreeHGlobal(modePtr);
        }
    }

    public bool SetTopology(string topology)
    {
        uint flag = topology switch
        {
            DisplayTopologies.Internal => SDC_TOPOLOGY_INTERNAL,
            DisplayTopologies.Clone => SDC_TOPOLOGY_CLONE,
            DisplayTopologies.Extend => SDC_TOPOLOGY_EXTEND,
            DisplayTopologies.External => SDC_TOPOLOGY_EXTERNAL,
            _ => 0
        };
        if (flag == 0) return false;

        // Сначала проверяем, что Windows примет режим: так нерабочая смена не оставляет экран в неопределённом состоянии
        if (SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SDC_VALIDATE | flag) != ERROR_SUCCESS) return false;

        var res = SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SDC_APPLY | flag);
        return res == ERROR_SUCCESS;
    }

    public string? CaptureCurrentConfig()
    {
        uint paths = 0, modes = 0;
        if (GetDisplayConfigBufferSizes(QDC_DATABASE_CURRENT, out paths, out modes) != ERROR_SUCCESS || paths == 0)
            return null;

        int pathSize = (int)(paths * 72);
        int modeSize = (int)(modes * 64);
        var pathPtr = Marshal.AllocHGlobal(pathSize);
        var modePtr = Marshal.AllocHGlobal(modeSize);
        try
        {
            uint topologyId;
            if (QueryDisplayConfig(QDC_DATABASE_CURRENT, ref paths, pathPtr, ref modes, modePtr, out topologyId) != ERROR_SUCCESS)
                return null;

            var pathBytes = new byte[pathSize];
            Marshal.Copy(pathPtr, pathBytes, 0, pathSize);

            var modeBytes = new byte[modeSize];
            Marshal.Copy(modePtr, modeBytes, 0, modeSize);

            var snapshot = new CcdSnapshot
            {
                PathsCount = paths,
                ModesCount = modes,
                PathBase64 = Convert.ToBase64String(pathBytes),
                ModeBase64 = Convert.ToBase64String(modeBytes),
            };
            return JsonSerializer.Serialize(snapshot);
        }
        finally
        {
            Marshal.FreeHGlobal(pathPtr);
            Marshal.FreeHGlobal(modePtr);
        }
    }

    public bool ValidateConfig(string encodedConfig) =>
        CallSetDisplayConfig(encodedConfig, SDC_VALIDATE | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES);

    public bool ApplyConfig(string encodedConfig) =>
        CallSetDisplayConfig(encodedConfig, SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE);

    private static bool CallSetDisplayConfig(string encodedConfig, uint flags)
    {
        try
        {
            var snapshot = JsonSerializer.Deserialize<CcdSnapshot>(encodedConfig);
            if (snapshot is null) return false;

            var pathBytes = Convert.FromBase64String(snapshot.PathBase64);
            var modeBytes = Convert.FromBase64String(snapshot.ModeBase64);

            var pathPtr = Marshal.AllocHGlobal(pathBytes.Length);
            var modePtr = Marshal.AllocHGlobal(modeBytes.Length);
            try
            {
                Marshal.Copy(pathBytes, 0, pathPtr, pathBytes.Length);
                Marshal.Copy(modeBytes, 0, modePtr, modeBytes.Length);
                return SetDisplayConfig(snapshot.PathsCount, pathPtr, snapshot.ModesCount, modePtr, flags) == ERROR_SUCCESS;
            }
            finally
            {
                Marshal.FreeHGlobal(pathPtr);
                Marshal.FreeHGlobal(modePtr);
            }
        }
        catch
        {
            return false;
        }
    }

    private void WithPhysicalMonitor(string monitorId, Action<IntPtr> action)
    {
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (!GetMonitorInfo(hMon, ref mi)) return true;

            var deviceName = mi.szDevice;
            var (_, deviceId) = GetMonitorDeviceInfo(deviceName);

            uint count = 0;
            if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count) && count > 0)
            {
                var physical = new PHYSICAL_MONITOR[count];
                if (GetPhysicalMonitorsFromHMONITOR(hMon, count, physical))
                {
                    for (int i = 0; i < count; i++)
                    {
                        var curId1 = !string.IsNullOrEmpty(deviceId) ? $"{deviceId}_{i}" : $"{deviceName}_{i}";
                        var curId2 = $"{deviceName}_{i}";
                        // Только точное совпадение. Раньше проверка по префиксу имени устройства принимала DISPLAY1 за DISPLAY10
                        if (curId1 == monitorId || curId2 == monitorId)
                        {
                            try { action(physical[i].hPhysicalMonitor); }
                            catch { /* ignore individual DDC/CI failure */ }
                        }
                    }
                    DestroyPhysicalMonitors(count, physical);
                }
            }
            return true;
        }, IntPtr.Zero);
    }

    private static (string? FriendlyName, string? DeviceId) GetMonitorDeviceInfo(string adapterName)
    {
        try
        {
            var dev = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (EnumDisplayDevices(adapterName, 0, ref dev, 1)) // 1 = EDID_MONITOR
            {
                return (dev.DeviceString, dev.DeviceID);
            }
        }
        catch { /* ignore */ }
        return (null, null);
    }

    private sealed record WmiBrightness(string? ModelCode, int Value);

    /// <summary>
    /// Яркость встроенной матрицы ноутбука и код её модели. Запросы WMI ограничены по времени: на части систем
    /// служба отвечает минутами и без ограничения заблокировала бы рабочий поток мониторов.
    /// </summary>
    private static WmiBrightness? TryGetWmiBrightness()
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\wmi", new ConnectionOptions { Timeout = TimeSpan.FromSeconds(3) });
            scope.Connect();
            var query = new ObjectQuery("SELECT InstanceName, CurrentBrightness FROM WmiMonitorBrightness");
            using var searcher = new ManagementObjectSearcher(scope, query, new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(3) });
            foreach (ManagementObject mo in searcher.Get())
            {
                if (mo["CurrentBrightness"] is { } val)
                    return new WmiBrightness(ModelCodeOf(mo["InstanceName"] as string), Convert.ToInt32(val));
            }
        }
        catch { /* WMI не поддерживается, не ноутбук или не ответила вовремя */ }
        return null;
    }

    /// <summary>Совпадение кода модели с WMI-матрицей. Без кода у обеих сторон считаем, что это не встроенный экран.</summary>
    private static bool IsInternalPanel(string? monitorModel, string? wmiModel) =>
        !string.IsNullOrEmpty(monitorModel) && string.Equals(monitorModel, wmiModel, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Код модели из идентификатора: «\\?\DISPLAY#SNYE903#5&amp;...», «MONITOR\SNYE903\{...}» или «DISPLAY\SNYE903\4&amp;...».
    /// </summary>
    private static string? ModelCodeOf(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var parts = id.Contains('#') ? id.Split('#') : id.Split('\\');
        return parts.Length >= 2 && parts[1].Length > 0 ? parts[1] : null;
    }

    /// <summary>
    /// Имя монитора из его EDID в реестре. Windows называет любой монитор без драйвера «Универсальный монитор PnP»,
    /// поэтому два разных экрана иначе неотличимы.
    /// </summary>
    private static string? EdidNameFor(string? deviceId)
    {
        if (string.IsNullOrEmpty(deviceId)) return null;
        try
        {
            if (deviceId.Contains('#'))
            {
                // \\?\DISPLAY#SNYE903#5&cb7ac0e&0&UID24832#{guid}: ключ реестра Enum\DISPLAY\SNYE903\5&cb7ac0e&0&UID24832
                var parts = deviceId.Split('#');
                if (parts.Length < 3) return null;
                using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{parts[1]}\{parts[2]}\Device Parameters");
                return key?.GetValue("EDID") is byte[] edid ? EdidParser.TryGetMonitorName(edid) : null;
            }

            // MONITOR\SNYE903\{4d36e96e-...}\0001: ищем экземпляр по значению Driver
            var seg = deviceId.Split('\\');
            if (seg.Length < 4) return null;
            var driver = seg[2] + "\\" + seg[3];
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY\" + seg[1]);
            if (root is null) return null;
            foreach (var instance in root.GetSubKeyNames())
            {
                using var inst = root.OpenSubKey(instance);
                if (!string.Equals(inst?.GetValue("Driver") as string, driver, StringComparison.OrdinalIgnoreCase)) continue;
                using var parameters = inst!.OpenSubKey("Device Parameters");
                return parameters?.GetValue("EDID") is byte[] data ? EdidParser.TryGetMonitorName(data) : null;
            }
        }
        catch { /* нет доступа к реестру или нестандартный идентификатор: останется имя из Windows */ }
        return null;
    }

    private static bool TrySetWmiBrightness(int brightness)
    {
        try
        {
            using var searcher = new ManagementClass(@"root\wmi:WmiMonitorBrightnessMethods");
            foreach (ManagementObject mo in searcher.GetInstances())
            {
                mo.InvokeMethod("WmiSetBrightness", new object[] { 1, (byte)brightness });
                return true;
            }
        }
        catch { /* WMI не поддерживается */ }
        return false;
    }

    public void Dispose()
    {
        // Дескрипторы DDC/CI закрываются сразу в DestroyPhysicalMonitors.
    }

    private sealed class CcdSnapshot
    {
        public uint PathsCount { get; set; }
        public uint ModesCount { get; set; }
        public string PathBase64 { get; set; } = "";
        public string ModeBase64 { get; set; } = "";
    }
}
