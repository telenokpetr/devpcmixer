using System.Management;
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

    public IReadOnlyList<DisplayMonitor> GetMonitors()
    {
        var result = new List<DisplayMonitor>();
        var internalBrightness = TryGetWmiBrightness();

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (!GetMonitorInfo(hMon, ref mi)) return true;

            var deviceName = mi.szDevice;
            var (friendlyName, deviceId) = GetMonitorDeviceInfo(deviceName);

            uint count = 0;
            if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count) && count > 0)
            {
                var physical = new PHYSICAL_MONITOR[count];
                if (GetPhysicalMonitorsFromHMONITOR(hMon, count, physical))
                {
                    for (int i = 0; i < count; i++)
                    {
                        var hPhys = physical[i].hPhysicalMonitor;
                        var monId = !string.IsNullOrEmpty(deviceId) ? $"{deviceId}_{i}" : $"{deviceName}_{i}";
                        var name = !string.IsNullOrEmpty(friendlyName) ? friendlyName : physical[i].szPhysicalMonitorDescription;
                        if (string.IsNullOrWhiteSpace(name)) name = $"Монитор {result.Count + 1}";

                        int? brightness = null;
                        int? contrast = null;
                        int? activeInput = null;
                        var caps = new List<string>();

                        // DDC/CI Brightness
                        if (GetMonitorBrightness(hPhys, out var minB, out var curB, out var maxB))
                        {
                            brightness = (int)curB;
                            caps.Add(MonitorCapabilities.Brightness);
                        }

                        // DDC/CI Contrast
                        if (GetMonitorContrast(hPhys, out var minC, out var curC, out var maxC))
                        {
                            contrast = (int)curC;
                            caps.Add(MonitorCapabilities.Contrast);
                        }

                        // DDC/CI Input (VCP 0x60)
                        if (GetVCPFeatureAndVCPFeatureReply(hPhys, 0x60, out _, out var curInput, out _))
                        {
                            activeInput = (int)curInput;
                            caps.Add(MonitorCapabilities.Input);
                        }

                        // Fallback для ноутбучной встроенной матрицы (WMI)
                        bool isInternal = false;
                        if (brightness is null && internalBrightness.HasValue)
                        {
                            brightness = internalBrightness.Value;
                            caps.Add(MonitorCapabilities.Brightness);
                            isInternal = true;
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
                            IsOnline: true));
                    }
                    DestroyPhysicalMonitors(count, physical);
                }
            }
            else if (internalBrightness.HasValue)
            {
                // Если физические мониторы через dxva2 вообще не отдались, но есть WMI-яркость матрицы
                var monId = $"{deviceName}_internal";
                result.Add(new DisplayMonitor(
                    Id: monId,
                    Name: !string.IsNullOrEmpty(friendlyName) ? friendlyName : "Встроенный экран",
                    IsInternal: true,
                    Brightness: internalBrightness.Value,
                    Contrast: null,
                    SupportedCapabilities: new[] { MonitorCapabilities.Brightness },
                    Inputs: Array.Empty<MonitorInputDef>(),
                    ActiveInput: null,
                    IsOnline: true));
            }
            return true;
        }, IntPtr.Zero);

        return result;
    }

    public bool SetBrightness(string monitorId, int brightness)
    {
        brightness = Math.Clamp(brightness, 0, 100);

        // Если это внутренний дисплей или содержит "_internal", пробуем через WMI
        if (monitorId.Contains("internal", StringComparison.OrdinalIgnoreCase))
        {
            if (TrySetWmiBrightness(brightness)) return true;
        }

        bool success = false;
        WithPhysicalMonitor(monitorId, hPhys =>
        {
            if (SetMonitorBrightness(hPhys, (uint)brightness))
                success = true;
        });

        // Если DDC/CI не справился, пробуем WMI как резерв
        if (!success)
        {
            success = TrySetWmiBrightness(brightness);
        }

        return success;
    }

    public bool SetContrast(string monitorId, int contrast)
    {
        contrast = Math.Clamp(contrast, 0, 100);
        bool success = false;
        WithPhysicalMonitor(monitorId, hPhys =>
        {
            if (SetMonitorContrast(hPhys, (uint)contrast))
                success = true;
        });
        return success;
    }

    public bool SetInput(string monitorId, int inputCode)
    {
        bool success = false;
        WithPhysicalMonitor(monitorId, hPhys =>
        {
            if (SetVCPFeature(hPhys, 0x60, (uint)inputCode))
                success = true;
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

    public bool ApplyConfig(string encodedConfig)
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

                var res = SetDisplayConfig(
                    snapshot.PathsCount,
                    pathPtr,
                    snapshot.ModesCount,
                    modePtr,
                    SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE);

                return res == ERROR_SUCCESS;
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
                        if (curId1 == monitorId || curId2 == monitorId || monitorId.StartsWith(deviceName, StringComparison.OrdinalIgnoreCase))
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

    private static int? TryGetWmiBrightness()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (ManagementObject mo in searcher.Get())
            {
                if (mo["CurrentBrightness"] is { } val)
                    return Convert.ToInt32(val);
            }
        }
        catch { /* WMI не поддерживается или не ноутбук */ }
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
