namespace DeckPanel.Core.Actions;

/// <summary>
/// Разбор строки сочетания клавиш ("Ctrl+Shift+Esc") в коды виртуальных клавиш Windows.
/// Неизвестное название клавиши делает всё сочетание недействительным: раньше такие клавиши молча пропускались,
/// и опечатка вроде "Ctrl+Shift+Escc" нажимала одни лишь Ctrl и Shift.
/// </summary>
public static class HotkeyParser
{
    /// <summary>Максимум клавиш в сочетании: защита от слишком длинных строк в конфиге.</summary>
    public const int MaxKeys = 8;

    public sealed record ParseResult(IReadOnlyList<byte> Keys, string? Error)
    {
        public bool Success => Error is null && Keys.Count > 0;
    }

    public static ParseResult Parse(string? combo)
    {
        if (string.IsNullOrWhiteSpace(combo))
            return new ParseResult(Array.Empty<byte>(), "Не указана комбинация клавиш");

        var parts = combo.Split(new[] { '+', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return new ParseResult(Array.Empty<byte>(), "Не указана комбинация клавиш");
        if (parts.Length > MaxKeys) return new ParseResult(Array.Empty<byte>(), $"В комбинации больше {MaxKeys} клавиш");

        var keys = new List<byte>();
        foreach (var part in parts)
        {
            var vk = VirtualKey(part);
            if (vk == 0) return new ParseResult(Array.Empty<byte>(), $"Неизвестная клавиша: {part}");
            if (!keys.Contains(vk)) keys.Add(vk);
        }
        return new ParseResult(keys, null);
    }

    public const uint ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModWin = 0x8, ModNoRepeat = 0x4000;

    /// <summary>
    /// Разбирает сочетание для глобальной горячей клавиши (RegisterHotKey): модификаторы и одна основная клавиша.
    /// Основная клавиша без модификаторов допустима только для F1..F24 и медиаклавиш: иначе обычная буква перестала бы печататься.
    /// </summary>
    public static bool TryParseRegistration(string? combo, out uint modifiers, out uint virtualKey, out string? error)
    {
        modifiers = 0;
        virtualKey = 0;
        var parsed = Parse(combo);
        if (!parsed.Success) { error = parsed.Error; return false; }

        foreach (var vk in parsed.Keys)
        {
            switch (vk)
            {
                case 0x11: modifiers |= ModControl; break;
                case 0x12: modifiers |= ModAlt; break;
                case 0x10: modifiers |= ModShift; break;
                case 0x5B: modifiers |= ModWin; break;
                default:
                    if (virtualKey != 0) { error = "В сочетании должна быть одна основная клавиша и любые Ctrl, Alt, Shift, Win"; return false; }
                    virtualKey = vk;
                    break;
            }
        }
        if (virtualKey == 0) { error = "Кроме Ctrl, Alt, Shift и Win нужна ещё одна клавиша"; return false; }

        var functionOrMedia = virtualKey is >= 0x70 and <= 0x87 or >= 0xAD and <= 0xB3;
        if (modifiers == 0 && !functionOrMedia)
        {
            error = "Обычная клавиша без Ctrl, Alt, Shift или Win перестала бы печататься. Добавьте модификатор или выберите F1–F24";
            return false;
        }
        error = null;
        return true;
    }

    /// <summary>
    /// Клавиши, которым при эмуляции нужен флаг расширенных. Без него стрелки, Home, End, Insert и Delete
    /// воспринимаются как клавиши цифровой панели и при выключенном NumLock работают неверно.
    /// </summary>
    public static bool IsExtended(byte vk) => vk is
        0x21 or 0x22 or 0x23 or 0x24      // PageUp, PageDown, End, Home
        or 0x25 or 0x26 or 0x27 or 0x28   // стрелки
        or 0x2D or 0x2E                   // Insert, Delete
        or 0x5B or 0x5C;                  // левая и правая клавиши Windows

    public static byte VirtualKey(string key)
    {
        var lower = key.Trim().ToLowerInvariant();
        return lower switch
        {
            "ctrl" or "control" => 0x11,
            "shift" => 0x10,
            "alt" => 0x12,
            "win" or "windows" or "super" => 0x5B,
            "enter" or "return" => 0x0D,
            "esc" or "escape" => 0x1B,
            "space" => 0x20,
            "tab" => 0x09,
            "backspace" => 0x08,
            "delete" or "del" => 0x2E,
            "insert" => 0x2D,
            "home" => 0x24,
            "end" => 0x23,
            "pageup" or "pgup" => 0x21,
            "pagedown" or "pgdn" => 0x22,
            "up" => 0x26,
            "down" => 0x28,
            "left" => 0x25,
            "right" => 0x27,
            "media_play_pause" or "play" or "pause" => 0xB3,
            "media_next" or "next" => 0xB0,
            "media_prev" or "prev" => 0xB1,
            "media_stop" or "stop" => 0xB2,
            "volume_mute" or "volmute" => 0xAD,
            "volume_down" or "voldown" => 0xAE,
            "volume_up" or "volup" => 0xAF,
            "printscreen" or "prtscn" => 0x2C,
            _ when lower.Length >= 2 && lower[0] == 'f' && int.TryParse(lower[1..], out var n) && n is >= 1 and <= 24 => (byte)(0x6F + n),
            _ when lower.Length == 1 && lower[0] is >= 'a' and <= 'z' => (byte)(lower[0] - 'a' + 0x41),
            _ when lower.Length == 1 && lower[0] is >= '0' and <= '9' => (byte)(lower[0] - '0' + 0x30),
            _ => 0,
        };
    }
}
