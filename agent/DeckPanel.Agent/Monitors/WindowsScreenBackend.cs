using System.Runtime.InteropServices;
using DeckPanel.Core.Monitors;

namespace DeckPanel.Agent.Monitors;

/// <summary>
/// Инструменты экрана Windows: курсор и замок мыши (user32), смена основного монитора (ChangeDisplaySettingsEx) и затемнение.
/// Затемнение это чёрные окна без рамки поверх нужного монитора: они пропускают мышь и не берут фокус, поэтому работают
/// на любом экране, включая телевизоры без DDC/CI. Окнами занимается отдельный поток с очередью сообщений.
/// </summary>
internal sealed class WindowsScreenBackend : IScreenBackend
{
    #region P/Invoke

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields;
        public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency, dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool ClipCursor(ref RECT rect);
    [DllImport("user32.dll", EntryPoint = "ClipCursor")] private static extern bool ClipCursorRelease(IntPtr rect);
    [DllImport("user32.dll")] private static extern bool GetClipCursor(out RECT rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string? device, uint index, ref DISPLAY_DEVICE dd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsEx(string device, int mode, ref DEVMODE dm, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsEx(string? device, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr param);
    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsEx", CharSet = CharSet.Unicode)] private static extern int ApplyDisplaySettings(string? device, IntPtr dm, IntPtr hwnd, uint flags, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private const int EnumCurrentSettings = -1;
    private const uint DisplayAttachedToDesktop = 0x1;
    private const uint CdsUpdateRegistry = 0x1, CdsSetPrimary = 0x10, CdsNoReset = 0x10000000;
    private const uint DmPosition = 0x20;
    private const uint SwpNoActivate = 0x10, SwpShowWindow = 0x40;
    private const int WsExToolWindow = 0x80, WsExTransparent = 0x20, WsExLayered = 0x80000, WsExNoActivate = 0x8000000;

    #endregion

    private readonly Thread _ui;
    private readonly ManualResetEventSlim _ready = new();
    private readonly Dictionary<string, OverlayForm> _overlays = new(); // только из потока окон
    private Control? _marshal;
    private bool _disposed;

    public WindowsScreenBackend()
    {
        _ui = new Thread(UiLoop) { IsBackground = true, Name = "DeckPanel.Overlays" };
        _ui.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    private void UiLoop()
    {
        _marshal = new Control();
        _marshal.CreateControl();
        _ = _marshal.Handle; // дескриптор нужен для Invoke из других потоков
        _ready.Set();
        Application.Run();
    }

    private void OnUi(Action action)
    {
        var m = _marshal;
        if (m is null || !m.IsHandleCreated || _disposed) return;
        try { m.Invoke(action); }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    // ------------------------------------------------------------------ курсор

    public bool MoveCursor(int x, int y) => SetCursorPos(x, y);

    public bool ClipCursor(ScreenRect? area)
    {
        if (area is null) return ClipCursorRelease(IntPtr.Zero);
        var r = new RECT { left = area.X, top = area.Y, right = area.X + area.Width, bottom = area.Y + area.Height };
        return ClipCursor(ref r);
    }

    public ScreenRect? GetClip()
    {
        if (!GetClipCursor(out var r)) return null;
        // без замка Windows возвращает весь виртуальный рабочий стол; сравнивать с монитором нужно именно прямоугольник
        return new ScreenRect(r.left, r.top, r.right - r.left, r.bottom - r.top);
    }

    // -------------------------------------------------------- основной монитор

    public bool SetPrimary(string device)
    {
        var modes = new List<(string Device, DEVMODE Mode)>();
        for (uint i = 0; ; i++)
        {
            var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (!EnumDisplayDevices(null, i, ref dd, 0)) break;
            if ((dd.StateFlags & DisplayAttachedToDesktop) == 0) continue;
            var dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
            if (EnumDisplaySettingsEx(dd.DeviceName, EnumCurrentSettings, ref dm, 0)) modes.Add((dd.DeviceName, dm));
        }

        var target = modes.FindIndex(m => string.Equals(m.Device, device, StringComparison.OrdinalIgnoreCase));
        if (target < 0) return false;
        var (tx, ty) = (modes[target].Mode.dmPositionX, modes[target].Mode.dmPositionY);
        if (tx == 0 && ty == 0) return true; // уже основной

        // Сдвигаем все экраны так, чтобы выбранный оказался в (0,0): взаимное расположение при этом не меняется
        foreach (var (dev, mode) in modes)
        {
            var dm = mode;
            dm.dmFields = DmPosition;
            dm.dmPositionX -= tx;
            dm.dmPositionY -= ty;
            var flags = CdsUpdateRegistry | CdsNoReset | (string.Equals(dev, device, StringComparison.OrdinalIgnoreCase) ? CdsSetPrimary : 0);
            if (ChangeDisplaySettingsEx(dev, ref dm, IntPtr.Zero, flags, IntPtr.Zero) != 0) return false;
        }
        return ApplyDisplaySettings(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero) == 0;
    }

    // ------------------------------------------------------------- окна приложений

    public string? GetForegroundProcess()
    {
        var hWnd = GetForegroundWindow();
        if (hWnd == IntPtr.Zero) return null;
        GetWindowThreadProcessId(hWnd, out var pid);
        try { return System.Diagnostics.Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant(); }
        catch (Exception) { return null; }
    }

    public ScreenRect? GetForegroundWindowArea()
    {
        var hWnd = GetForegroundWindow();
        if (hWnd == IntPtr.Zero || !GetWindowRect(hWnd, out var r)) return null;
        var point = new POINT { x = (r.left + r.right) / 2, y = (r.top + r.bottom) / 2 };
        var monitor = MonitorFromPoint(point, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return null;
        return new ScreenRect(info.rcMonitor.left, info.rcMonitor.top, info.rcMonitor.right - info.rcMonitor.left, info.rcMonitor.bottom - info.rcMonitor.top);
    }

    public int MoveAppWindows(string processName, ScreenRect area, ISet<long> moved)
    {
        var target = new RECT { left = area.X, top = area.Y, right = area.X + area.Width, bottom = area.Y + area.Height };
        var count = 0;
        var pidNames = new Dictionary<uint, string?>();

        EnumWindows((hWnd, _) =>
        {
            try
            {
                if (moved.Contains(hWnd.ToInt64()) || !IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;
                if (GetWindow(hWnd, 4) != IntPtr.Zero) return true;                     // GW_OWNER: диалоги и всплывающие окна
                if ((GetWindowLong(hWnd, -20) & WsExToolWindow) != 0) return true;      // панели инструментов, подсказки
                if (GetWindowTextLength(hWnd) == 0) return true;                        // служебные окна без заголовка

                GetWindowThreadProcessId(hWnd, out var pid);
                if (!pidNames.TryGetValue(pid, out var name))
                {
                    try { name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant(); }
                    catch (Exception) { name = null; }
                    pidNames[pid] = name;
                }
                if (!string.Equals(name, processName, StringComparison.OrdinalIgnoreCase)) return true;

                moved.Add(hWnd.ToInt64()); // помечаем в любом случае: окно, уже стоящее на нужном мониторе, трогать не нужно
                if (!GetWindowRect(hWnd, out var r)) return true;
                var cx = (r.left + r.right) / 2;
                var cy = (r.top + r.bottom) / 2;
                if (cx >= target.left && cx < target.right && cy >= target.top && cy < target.bottom) return true;

                var maximized = IsZoomed(hWnd);
                if (maximized) ShowWindow(hWnd, 9); // SW_RESTORE: развёрнутое окно не сдвинуть, пока оно развёрнуто
                if (!GetWindowRect(hWnd, out r)) return true;
                var w = Math.Min(r.right - r.left, area.Width);
                var h = Math.Min(r.bottom - r.top, area.Height);
                var x = area.X + (area.Width - w) / 2;
                var y = area.Y + (area.Height - h) / 2;
                SetWindowPos(hWnd, IntPtr.Zero, x, y, w, h, SwpNoActivate | 0x4 /* SWP_NOZORDER */);
                // На мониторе с другим масштабом Windows сама пересчитывает размер окна и оно может не поместиться
                if (GetWindowRect(hWnd, out var after) && (after.right - after.left > area.Width || after.bottom - after.top > area.Height))
                {
                    w = Math.Min(after.right - after.left, area.Width);
                    h = Math.Min(after.bottom - after.top, area.Height);
                    SetWindowPos(hWnd, IntPtr.Zero, area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h, SwpNoActivate | 0x4);
                }
                if (maximized) ShowWindow(hWnd, 3); // SW_MAXIMIZE: на новом мониторе окно разворачивается снова
                count++;
            }
            catch (Exception) { /* окно исчезло во время обработки */ }
            return true;
        }, IntPtr.Zero);
        return count;
    }

    // ------------------------------------------------------------- затемнение

    public void SetDim(string device, ScreenRect area, int percent)
    {
        OnUi(() =>
        {
            if (percent <= 0)
            {
                if (_overlays.Remove(device, out var gone)) gone.Close();
                return;
            }
            if (!_overlays.TryGetValue(device, out var form))
            {
                form = new OverlayForm();
                _overlays[device] = form;
            }
            form.Opacity = Math.Clamp(percent, 1, 100) / 100.0;
            if (!form.Visible) form.Show();
            // Размер задаём напрямую: WinForms пересчитывает границы под DPI другого монитора
            SetWindowPos(form.Handle, new IntPtr(-1), area.X, area.Y, area.Width, area.Height, SwpNoActivate | SwpShowWindow);
        });
    }

    public void Identify(IReadOnlyList<(int Number, ScreenRect Area)> items, int milliseconds)
    {
        OnUi(() =>
        {
            foreach (var (number, area) in items)
            {
                var form = new IdentifyForm(number.ToString());
                form.Show();
                var size = Math.Max(160, Math.Min(area.Width, area.Height) / 4);
                SetWindowPos(form.Handle, new IntPtr(-1), area.CenterX - size / 2, area.CenterY - size / 2, size, size, SwpNoActivate | SwpShowWindow);
                var timer = new System.Windows.Forms.Timer { Interval = Math.Clamp(milliseconds, 500, 10_000) };
                timer.Tick += (_, _) => { timer.Stop(); timer.Dispose(); form.Close(); };
                timer.Start();
            }
        });
    }

    public void ClearDim()
    {
        OnUi(() =>
        {
            foreach (var form in _overlays.Values) form.Close();
            _overlays.Clear();
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        ClearDim();
        _disposed = true;
        try { _marshal?.BeginInvoke(() => Application.ExitThread()); } catch (Exception) { }
        _ui.Join(TimeSpan.FromSeconds(2));
    }

    /// <summary>Большая цифра на тёмной подложке: номер монитора. Прозрачна для мыши, не берёт фокус.</summary>
    private sealed class IdentifyForm : Form
    {
        private readonly string _text;
        public IdentifyForm(string text)
        {
            _text = text;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(18, 18, 22);
            Opacity = 0.9;
            TopMost = true;
            DoubleBuffered = true;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WsExToolWindow | WsExTransparent | WsExLayered | WsExNoActivate;
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var border = new Pen(Color.FromArgb(242, 194, 0), 6);
            e.Graphics.DrawRectangle(border, 3, 3, Width - 7, Height - 7);
            using var font = new Font("Helvetica Neue", Height * 0.55f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.FromArgb(242, 194, 0));
            var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            e.Graphics.DrawString(_text, font, brush, new RectangleF(0, 0, Width, Height), format);
        }
    }

    /// <summary>Чёрное окно без рамки, прозрачное для мыши, без фокуса и значка на панели задач.</summary>
    private sealed class OverlayForm : Form
    {
        public OverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            TopMost = true;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WsExToolWindow | WsExTransparent | WsExLayered | WsExNoActivate;
                return cp;
            }
        }
    }
}
