using System.Text.RegularExpressions;

namespace DeckPanel.Core.Hardware;

/// <summary>Порт, который пробуют на наличие контроллера DeckPanel. ReadLine при молчании устройства бросает TimeoutException.</summary>
public interface IProbePort : IDisposable
{
    void Open();
    void WriteLine(string text);
    string? ReadLine();
}

/// <summary>
/// Поиск контроллера среди последовательных портов. Главное правило: порт, который не ответил рукопожатием,
/// всегда закрывается, а адоптируется только тот, что ответил. Раньше молчащий порт оставался открытым и недоступным
/// для других программ, а порт без ответа подключался «за компанию».
/// </summary>
public static partial class SerialProbe
{
    public const string Ping = "PING";

    // Устройства, которые никогда не пробуем: виртуальные порты Bluetooth (открытие порта может инициировать соединение
    // с сопряжённым устройством) и встроенные COM-порты материнской платы.
    private static readonly string[] ExcludedDevicePrefixes = { @"\Device\Bth", @"\Device\Serial" };

    public static bool IsHandshakeReply(string? reply)
    {
        var r = reply?.Trim();
        if (string.IsNullOrEmpty(r)) return false;
        return r is "PONG" or "WELCOME" || r.StartsWith("DECKPANEL", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Пробует порты по порядку и возвращает первый открытый порт, ответивший на PING, или null.
    /// Все остальные порты закрываются независимо от причины неудачи: тишина, ошибка открытия, чужой ответ.
    /// </summary>
    public static IProbePort? FindController(
        IEnumerable<string> portNames,
        Func<string, IProbePort> create,
        Action<string, Exception>? onFailure = null,
        CancellationToken ct = default)
    {
        foreach (var name in portNames)
        {
            if (ct.IsCancellationRequested) return null;

            IProbePort? probe = null;
            var adopted = false;
            try
            {
                probe = create(name);
                probe.Open();
                probe.WriteLine(Ping);
                if (IsHandshakeReply(probe.ReadLine()))
                {
                    adopted = true;
                    return probe;
                }
            }
            catch (Exception ex)
            {
                // тишина (таймаут), порт занят, нет доступа: просто идём к следующему
                onFailure?.Invoke(name, ex);
            }
            finally
            {
                if (!adopted) SafeDispose(probe);
            }
        }
        return null;
    }

    /// <summary>Отбирает порты для автоматической проверки: присутствующие сейчас, привязанные к USB, не Bluetooth и не встроенные.</summary>
    /// <param name="presentPorts">Имя устройства драйвера (\Device\USBSER000) → имя порта (COM5). Источник: реестр
    /// HKLM\HARDWARE\DEVICEMAP\SERIALCOMM, там только реально подключённые порты.</param>
    /// <param name="usbPortNames">Имена портов, закреплённые за USB-устройствами (реестр Enum\USB и Enum\FTDIBUS, значение PortName).
    /// В этом списке остаются и давно отключённые устройства, поэтому он используется только в пересечении с присутствующими.</param>
    public static IReadOnlyList<string> SelectUsbCandidates(
        IReadOnlyDictionary<string, string> presentPorts,
        IEnumerable<string> usbPortNames)
    {
        var usb = new HashSet<string>(usbPortNames.Where(n => !string.IsNullOrWhiteSpace(n)), StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var (device, port) in presentPorts)
        {
            if (string.IsNullOrWhiteSpace(port) || !usb.Contains(port)) continue;
            if (ExcludedDevicePrefixes.Any(prefix => device.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) continue;
            result.Add(port.ToUpperInvariant());
        }
        return result.OrderBy(PortNumber).ThenBy(n => n, StringComparer.Ordinal).ToList();
    }

    private static int PortNumber(string name)
    {
        var m = TrailingNumber().Match(name);
        return m.Success && int.TryParse(m.Groups[1].Value, out var n) ? n : int.MaxValue;
    }

    private static void SafeDispose(IDisposable? d)
    {
        try { d?.Dispose(); }
        catch (Exception) { /* порт мог уже закрыться */ }
    }

    [GeneratedRegex(@"(\d+)$")]
    private static partial Regex TrailingNumber();
}
