using System.IO.Ports;
using DeckPanel.Core.Hardware;
using Microsoft.Win32;

namespace DeckPanel.Agent.Hardware;

/// <summary>Настоящий COM-порт для <see cref="SerialProbe"/>. После успешного рукопожатия порт забирает мост.</summary>
internal sealed class SerialProbePort : IProbePort
{
    public SerialPort Port { get; }

    public SerialProbePort(string name, int baud)
    {
        Port = new SerialPort(name, baud)
        {
            ReadTimeout = 1000,
            WriteTimeout = 1000,
            DtrEnable = true,
            RtsEnable = true,
        };
    }

    public void Open() => Port.Open();
    public void WriteLine(string text) => Port.WriteLine(text);
    public string? ReadLine() => Port.ReadLine();

    public void Dispose()
    {
        try { if (Port.IsOpen) Port.Close(); }
        finally { Port.Dispose(); }
    }
}

internal static class UsbSerialPorts
{
    /// <summary>
    /// Порты для автопоиска: присутствующие сейчас, привязанные к USB-устройству, не Bluetooth и не встроенные.
    /// Данные берутся из реестра: это мгновенно и не зависит от WMI, который на части систем отвечает минутами.
    /// Если реестр прочитать не удалось, возвращается пустой список, а не все порты подряд.
    /// </summary>
    public static IReadOnlyList<string> Find()
    {
        try
        {
            return SerialProbe.SelectUsbCandidates(ReadPresentPorts(), ReadUsbPortNames());
        }
        catch (Exception)
        {
            return Array.Empty<string>();
        }
    }

    private static Dictionary<string, string> ReadPresentPorts()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
        if (key is null) return result;
        foreach (var device in key.GetValueNames())
            if (key.GetValue(device) is string port) result[device] = port;
        return result;
    }

    private static List<string> ReadUsbPortNames()
    {
        var names = new List<string>();
        foreach (var root in new[] { "USB", "FTDIBUS" })
        {
            using var rootKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + root);
            if (rootKey is null) continue;
            foreach (var device in rootKey.GetSubKeyNames())
            {
                using var deviceKey = rootKey.OpenSubKey(device);
                if (deviceKey is null) continue;
                foreach (var instance in deviceKey.GetSubKeyNames())
                {
                    using var parameters = deviceKey.OpenSubKey(instance + @"\Device Parameters");
                    if (parameters?.GetValue("PortName") is string port) names.Add(port);
                }
            }
        }
        return names;
    }
}
