using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using DeckPanel.Core.Tools;

namespace DeckPanel.Agent.Tools;

/// <summary>Запуск скриптов: AutoHotkey (v2 и v1), PowerShell, пакетные файлы и программы.</summary>
internal sealed class WindowsScriptRunner : IScriptRunner
{
    private static readonly string[] AhkCandidates =
    {
        @"C:\Program Files\AutoHotkey\v2\AutoHotkey64.exe",
        @"C:\Program Files\AutoHotkey\v2\AutoHotkey.exe",
        @"C:\Program Files\AutoHotkey\AutoHotkey64.exe",
        @"C:\Program Files\AutoHotkey\AutoHotkey.exe",
        @"C:\Program Files (x86)\AutoHotkey\AutoHotkey.exe",
    };

    public IReadOnlyList<string> SupportedExtensions { get; } = new[] { ".ahk", ".ps1", ".bat", ".cmd", ".exe" };

    private static string? FindAutoHotkey() => AhkCandidates.FirstOrDefault(File.Exists);

    public int? Start(string path, string args, out string? error)
    {
        error = null;
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            ProcessStartInfo psi;
            switch (ext)
            {
                case ".ahk":
                {
                    var ahk = FindAutoHotkey();
                    if (ahk is null) { error = "AutoHotkey не установлен (https://www.autohotkey.com)"; return null; }
                    psi = new ProcessStartInfo(ahk) { ArgumentList = { path } };
                    break;
                }
                case ".ps1":
                    psi = new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path } };
                    break;
                case ".bat":
                case ".cmd":
                    psi = new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", path } };
                    break;
                default:
                    psi = new ProcessStartInfo(path);
                    break;
            }
            foreach (var a in SplitArgs(args)) psi.ArgumentList.Add(a);
            psi.WorkingDirectory = Path.GetDirectoryName(path) ?? "";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = ext != ".exe";
            using var p = Process.Start(psi);
            return p?.Id;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    // Аргументы разделены пробелами; значения с пробелами берутся в двойные кавычки
    private static IEnumerable<string> SplitArgs(string args)
    {
        if (string.IsNullOrWhiteSpace(args)) yield break;
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var ch in args)
        {
            if (ch == '"') { quoted = !quoted; continue; }
            if (char.IsWhiteSpace(ch) && !quoted)
            {
                if (current.Length > 0) { yield return current.ToString(); current.Clear(); }
                continue;
            }
            current.Append(ch);
        }
        if (current.Length > 0) yield return current.ToString();
    }

    public bool Stop(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.Kill(entireProcessTree: true);
            p.WaitForExit(3000);
            return true;
        }
        catch (ArgumentException) { return true; } // процесса уже нет
        catch (Exception) { return false; }
    }

    public bool IsRunning(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (Exception) { return false; }
    }

    /// <summary>Работающие скрипты AutoHotkey по командной строке процесса. WMI может отвечать долго, поэтому ждём не больше пяти секунд.</summary>
    public IReadOnlyList<(string Path, int Pid)> FindRunning()
    {
        var result = new List<(string, int)>();
        try
        {
            var task = Task.Run(() =>
            {
                var list = new List<(string, int)>();
                using var searcher = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name LIKE 'AutoHotkey%'");
                foreach (var o in searcher.Get())
                {
                    var pid = Convert.ToInt32(o["ProcessId"]);
                    var line = o["CommandLine"] as string;
                    var script = ScriptPathFrom(line);
                    if (script is not null) list.Add((script, pid));
                }
                return list;
            });
            if (task.Wait(TimeSpan.FromSeconds(5))) result.AddRange(task.Result);
        }
        catch (Exception) { /* WMI недоступен: найденные скрипты просто не показываются */ }
        return result;
    }

    /// <summary>Путь скрипта из командной строки AutoHotkey: первый аргумент с расширением .ahk (в кавычках или без).</summary>
    internal static string? ScriptPathFrom(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return null;
        var parts = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var ch in commandLine)
        {
            if (ch == '"') { quoted = !quoted; continue; }
            if (char.IsWhiteSpace(ch) && !quoted) { if (current.Length > 0) { parts.Add(current.ToString()); current.Clear(); } continue; }
            current.Append(ch);
        }
        if (current.Length > 0) parts.Add(current.ToString());
        return parts.Skip(1).FirstOrDefault(p => p.EndsWith(".ahk", StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose() { }
}

/// <summary>Щелчки мыши в текущем положении курсора через SendInput.</summary>
internal sealed class WindowsMouseClicker : IMouseClicker
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public MOUSEINPUT mi; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    public void Click(string button)
    {
        var (down, up) = button switch
        {
            "right" => (0x0008u, 0x0010u),
            "middle" => (0x0020u, 0x0040u),
            _ => (0x0002u, 0x0004u),
        };
        var inputs = new[]
        {
            new INPUT { type = 0, mi = new MOUSEINPUT { dwFlags = down } },
            new INPUT { type = 0, mi = new MOUSEINPUT { dwFlags = up } },
        };
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }
}

/// <summary>Глобальные горячие клавиши через RegisterHotKey. Окно-приёмник живёт в своём потоке с очередью сообщений.</summary>
internal sealed class WindowsHotkeyBackend : IHotkeyBackend
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const int WmHotkey = 0x0312;
    private readonly Thread _ui;
    private readonly ManualResetEventSlim _ready = new();
    private MessageWindow? _window;
    private readonly HashSet<int> _registered = new();
    private bool _disposed;

    public event Action<int>? Pressed;

    public WindowsHotkeyBackend()
    {
        _ui = new Thread(() =>
        {
            _window = new MessageWindow(id => Pressed?.Invoke(id));
            _ready.Set();
            Application.Run();
        }) { IsBackground = true, Name = "DeckPanel.Hotkeys" };
        _ui.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    public bool Register(int id, uint modifiers, uint virtualKey)
    {
        var w = _window;
        if (w is null || _disposed) return false;
        var ok = false;
        try { w.Invoke(() => ok = RegisterHotKey(w.Handle, id, modifiers, virtualKey)); } catch (Exception) { return false; }
        if (ok) _registered.Add(id);
        return ok;
    }

    public void UnregisterAll()
    {
        var w = _window;
        if (w is null) return;
        try { w.Invoke(() => { foreach (var id in _registered) UnregisterHotKey(w.Handle, id); }); } catch (Exception) { }
        _registered.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        UnregisterAll();
        _disposed = true;
        try { _window?.BeginInvoke(() => Application.ExitThread()); } catch (Exception) { }
        _ui.Join(TimeSpan.FromSeconds(2));
    }

    /// <summary>Невидимое окно без отображения: получает WM_HOTKEY и принимает вызовы из других потоков (Invoke).</summary>
    private sealed class MessageWindow : Control
    {
        private readonly Action<int> _onHotkey;

        public MessageWindow(Action<int> onHotkey)
        {
            _onHotkey = onHotkey;
            CreateHandle();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey) _onHotkey((int)m.WParam);
            base.WndProc(ref m);
        }
    }
}
