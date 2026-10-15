using System.Runtime.InteropServices;

namespace DeckPanel.Agent.Audio;

/// <summary>
/// Устройство вывода для отдельного приложения, как в «Параметрах Windows → Звук → Громкость и настройки устройств для приложений».
/// Публичного API у этого нет: используется недокументированная фабрика Windows.Media.Internal.AudioPolicyConfig. Её интерфейс
/// зависит от сборки Windows, поэтому вызовы идут через таблицу методов вручную, а если подходящего интерфейса нет, функция
/// просто недоступна (<see cref="IsAvailable"/> = false) и ничего не вызывается.
/// Проверено на Windows 10 22H2 (сборка 19045).
/// </summary>
public static class WindowsAppAudioRouting
{
    // Известные варианты интерфейса фабрики: 21H2 и новее, и более ранние сборки. Методы SetPersisted/GetPersisted в обоих идут после 19 служебных.
    private static readonly Guid[] FactoryIids =
    {
        new("ab3d4648-e242-459f-b02f-541c70306324"),
        new("2a59116d-6c4f-45e0-a74f-707e3fef9258"),
    };

    private const int SlotSetPersisted = 25;
    private const int SlotGetPersisted = 26;
    private const int FlowRender = 0;
    private const string RenderSuffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetFn(IntPtr self, uint processId, int flow, int role, IntPtr hstring);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetFn(IntPtr self, uint processId, int flow, int role, out IntPtr hstring);

    [DllImport("api-ms-win-core-winrt-l1-1-0.dll")] private static extern int RoInitialize(int type);
    [DllImport("api-ms-win-core-winrt-l1-1-0.dll")] private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);
    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll")] private static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll")] private static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

    private static readonly object Gate = new();
    private static IntPtr _factory;
    private static bool _probed;

    /// <summary>true, если эта сборка Windows даёт управлять устройством вывода приложения.</summary>
    public static bool IsAvailable
    {
        get { lock (Gate) return Factory() != IntPtr.Zero; }
    }

    private static IntPtr Factory()
    {
        if (_probed) return _factory;
        _probed = true;
        try
        {
            RoInitialize(1); // MTA; если поток уже инициализирован, вернётся код «уже инициализировано», это нормально
            WindowsCreateString("Windows.Media.Internal.AudioPolicyConfig", "Windows.Media.Internal.AudioPolicyConfig".Length, out var classId);
            try
            {
                foreach (var iid in FactoryIids)
                {
                    var id = iid;
                    if (RoGetActivationFactory(classId, ref id, out var f) == 0 && f != IntPtr.Zero)
                    {
                        _factory = f;
                        break;
                    }
                }
            }
            finally { WindowsDeleteString(classId); }
        }
        catch (Exception) { _factory = IntPtr.Zero; }
        return _factory;
    }

    private static T Method<T>(IntPtr factory, int slot) where T : Delegate
    {
        var table = Marshal.ReadIntPtr(factory);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(table, slot * IntPtr.Size));
    }

    /// <summary>Идентификатор в формате, который принимает Windows: идентификатор устройства из MMDevice.ID в оболочке SWD#MMDEVAPI.</summary>
    public static string ToPersistedId(string endpointId) => $"\\\\?\\SWD#MMDEVAPI#{endpointId}{RenderSuffix}";

    /// <summary>Назначает приложению (процессу) устройство вывода; null или пустая строка возвращают устройство по умолчанию.</summary>
    public static bool Set(int processId, string? endpointId)
    {
        lock (Gate)
        {
            var factory = Factory();
            if (factory == IntPtr.Zero) return false;
            var value = string.IsNullOrEmpty(endpointId) ? "" : ToPersistedId(endpointId);
            IntPtr hstring = IntPtr.Zero;
            try
            {
                if (value.Length > 0 && WindowsCreateString(value, value.Length, out hstring) != 0) return false;
                var set = Method<SetFn>(factory, SlotSetPersisted);
                var ok = true;
                foreach (var role in new[] { 0, 1, 2 }) // console, multimedia, communications
                    ok &= set(factory, (uint)processId, FlowRender, role, hstring) == 0;
                return ok;
            }
            catch (Exception) { return false; }
            finally { if (hstring != IntPtr.Zero) WindowsDeleteString(hstring); }
        }
    }

    /// <summary>Устройство, назначенное процессу: идентификатор MMDevice.ID или null, если используется устройство по умолчанию.</summary>
    public static string? Get(int processId)
    {
        lock (Gate)
        {
            var factory = Factory();
            if (factory == IntPtr.Zero) return null;
            try
            {
                var get = Method<GetFn>(factory, SlotGetPersisted);
                if (get(factory, (uint)processId, FlowRender, 1, out var hstring) != 0 || hstring == IntPtr.Zero) return null;
                try
                {
                    var raw = WindowsGetStringRawBuffer(hstring, out var len);
                    var text = raw == IntPtr.Zero ? "" : Marshal.PtrToStringUni(raw, (int)len);
                    var prefix = "\\\\?\\SWD#MMDEVAPI#";
                    if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !text.EndsWith(RenderSuffix, StringComparison.OrdinalIgnoreCase)) return null;
                    return text[prefix.Length..^RenderSuffix.Length];
                }
                finally { WindowsDeleteString(hstring); }
            }
            catch (Exception) { return null; }
        }
    }
}
