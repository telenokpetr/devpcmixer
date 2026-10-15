using System.Runtime.InteropServices;

namespace DeckPanel.Agent.Audio.Loopback;

/// <summary>
/// Поиск корневого процесса приложения. У браузеров на основе Chromium звук выдаёт дочерний процесс аудиослужбы,
/// а захват «процесс и его дочерние» нужно запускать на родителе, иначе вкладки и другие процессы приложения не попадут в захват.
/// Корнем считается самый верхний предок с тем же именем исполняемого файла.
/// </summary>
internal static class ProcessTree
{
    private const uint SnapProcess = 0x2;
    private static readonly IntPtr InvalidHandle = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>Корень дерева процессов приложения, к которому относится pid. Если определить не удалось, возвращается сам pid.</summary>
    public static int RootPid(int pid)
    {
        var table = Snapshot();
        return Resolve(pid, table);
    }

    /// <summary>Чистая часть поиска корня по таблице процессов: pid → (родитель, имя). Выделена для проверки.</summary>
    internal static int Resolve(int pid, IReadOnlyDictionary<int, (int Parent, string Name)> table)
    {
        if (!table.TryGetValue(pid, out var self)) return pid;

        var current = pid;
        var name = self.Name;
        for (var depth = 0; depth < 32; depth++)
        {
            if (!table.TryGetValue(current, out var entry)) break;
            if (!table.TryGetValue(entry.Parent, out var parent)) break;
            if (!string.Equals(parent.Name, name, StringComparison.OrdinalIgnoreCase)) break;
            if (entry.Parent == current) break;
            current = entry.Parent;
        }
        return current;
    }

    private static Dictionary<int, (int Parent, string Name)> Snapshot()
    {
        var table = new Dictionary<int, (int, string)>();
        var snapshot = CreateToolhelp32Snapshot(SnapProcess, 0);
        if (snapshot == InvalidHandle || snapshot == IntPtr.Zero) return table;
        try
        {
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            if (!Process32FirstW(snapshot, ref entry)) return table;
            do
            {
                table[(int)entry.ProcessId] = ((int)entry.ParentProcessId, entry.ExeFile);
            }
            while (Process32NextW(snapshot, ref entry));
        }
        finally
        {
            CloseHandle(snapshot);
        }
        return table;
    }
}
