using System.Text;

namespace DeckPanel.Core.Monitors;

/// <summary>
/// Разбор EDID монитора (стандарт VESA E-EDID, блок 128 байт). Нужен, чтобы показывать настоящие имена вместо
/// «Универсальный монитор PnP», которое Windows даёт любому телевизору и очкам без драйвера.
/// </summary>
public static class EdidParser
{
    private const int BlockSize = 128;
    private static readonly byte[] Header = { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 };

    /// <summary>Имя из дескриптора 0xFC («Monitor name»). Возвращает null, если EDID повреждён или имени нет.</summary>
    public static string? TryGetMonitorName(byte[]? edid)
    {
        if (!IsValid(edid)) return null;

        // четыре дескриптора по 18 байт, начиная со смещения 54
        for (var offset = 54; offset <= 108; offset += 18)
        {
            // дескриптор-строка: первые два байта 00 00, третий 00, четвёртый тип; 0xFC = имя монитора
            if (edid![offset] != 0 || edid[offset + 1] != 0 || edid[offset + 2] != 0 || edid[offset + 3] != 0xFC) continue;

            var text = Encoding.ASCII.GetString(edid, offset + 5, 13);
            var end = text.IndexOf('\n');
            if (end >= 0) text = text[..end];
            text = new string(text.Where(c => c >= 0x20 && c < 0x7F).ToArray()).Trim();
            if (text.Length > 0) return text;
        }
        return null;
    }

    /// <summary>Трёхбуквенный код производителя из байтов 8 и 9, например "SNY" или "GSM".</summary>
    public static string? TryGetManufacturer(byte[]? edid)
    {
        if (!IsValid(edid)) return null;
        var value = (edid![8] << 8) | edid[9];
        var letters = new[] { (value >> 10) & 0x1F, (value >> 5) & 0x1F, value & 0x1F };
        if (letters.Any(l => l is < 1 or > 26)) return null;
        return new string(letters.Select(l => (char)('A' + l - 1)).ToArray());
    }

    private static bool IsValid(byte[]? edid)
    {
        if (edid is null || edid.Length < BlockSize) return false;
        for (var i = 0; i < Header.Length; i++)
            if (edid[i] != Header[i]) return false;

        // сумма всех байтов блока по модулю 256 должна быть равна нулю
        var sum = 0;
        for (var i = 0; i < BlockSize; i++) sum += edid[i];
        return (sum & 0xFF) == 0;
    }
}
