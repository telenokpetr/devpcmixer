using System.Text.RegularExpressions;

namespace DeckPanel.Core.Voice;

public enum VoiceIntentKind
{
    None,
    SetVolume,      // громкость [канала] N
    Louder,         // громче [канала]
    Quieter,        // тише [канала]
    Mute,           // выключи звук [канала]
    Unmute,         // включи звук [канала]
    MuteAll,        // выключи весь звук
    UnmuteAll,      // включи весь звук
    Mix,            // микс на зрителей | на себя
    Page,           // следующая | предыдущая страница
    Profile,        // следующий | предыдущий профиль
    Topology,       // режим экранов
    LockMouse,      // запри мышь
    UnlockMouse,    // отпусти мышь
    BlackScreen,    // чёрный экран
    Release,        // верни экран
    NextDisplay,    // курсор на следующий экран
}

/// <summary>Распознанное намерение. Channel: идентификатор канала микшера или null для основной громкости. Value: число или направление (+1/-1).</summary>
public sealed record VoiceIntent(VoiceIntentKind Kind, string? Channel = null, int Value = 0, string? Text = null);

/// <summary>
/// Разбор русских голосовых команд управления DeckPanel. Работает с текстом после распознавания, например от голосового помощника Ирина,
/// поэтому не зависит от движка речи. Числа принимаются цифрами и словами («тридцать»), форма слов не важна («игры», «игра»).
/// </summary>
public static class VoiceCommands
{
    private static readonly (string Pattern, string Channel, string Title)[] ChannelWords =
    {
        (@"\bигр\w*", "game", "игры"),
        (@"\bчат\w*|\bдискорд\w*|\bобщени\w*", "chat", "чата"),
        (@"\bмузык\w*", "music", "музыки"),
        (@"\bсистем\w*", "system", "системных звуков"),
        (@"\bмикрофон\w*|\bмик\b", "mic", "микрофона"),
        (@"\bлини\w*|\bлайн\w*", "linein", "линейного входа"),
        (@"\bдополнительн\w*|\bаукс\w*", "aux", "дополнительного канала"),
    };

    public static string ChannelTitle(string channel) => ChannelWords.FirstOrDefault(c => c.Channel == channel).Title ?? channel;

    public static VoiceIntent Parse(string? phrase)
    {
        var text = Normalize(phrase);
        if (text.Length == 0) return new VoiceIntent(VoiceIntentKind.None);

        var channel = FindChannel(text);
        var number = FindNumber(text);

        if (Has(text, @"^(режим|экран\w*)") || Has(text, @"\bрежим\w* экран\w*"))
        {
            var mode =
                Has(text, @"дублир|клон|одинаков") ? "clone" :
                Has(text, @"расшир|продлени") ? "extend" :
                Has(text, @"только (втор|внешн)") ? "external" :
                Has(text, @"только (основн|главн|первый|компьютер)|один экран") ? "internal" : null;
            if (mode is not null) return new VoiceIntent(VoiceIntentKind.Topology, Text: mode);
        }

        if (Has(text, @"(запри|заблокируй|зафиксируй|держи) (мышь|курсор)")) return new VoiceIntent(VoiceIntentKind.LockMouse);
        if (Has(text, @"(отпусти|разблокируй|освободи|сними замок|сними блокировку)\w*( (мышь|курсор))?") && Has(text, @"мышь|курсор|замок|блокиров"))
            return new VoiceIntent(VoiceIntentKind.UnlockMouse);
        if (Has(text, @"(чёрный|черный|выключи|погаси) экран") && !Has(text, @"режим")) return new VoiceIntent(VoiceIntentKind.BlackScreen);
        if (Has(text, @"(верни|включи|зажги|покажи|сними затемнение)\w* (экран|затемнение)|сними затемнение")) return new VoiceIntent(VoiceIntentKind.Release);
        if (Has(text, @"курсор на (следующ|другой|соседн)")) return new VoiceIntent(VoiceIntentKind.NextDisplay);

        if (Has(text, @"страниц"))
        {
            if (Has(text, @"следующ|дальше|вперёд|вперед")) return new VoiceIntent(VoiceIntentKind.Page, Value: 1);
            if (Has(text, @"предыдущ|назад|прошлую")) return new VoiceIntent(VoiceIntentKind.Page, Value: -1);
        }
        if (Has(text, @"профил"))
        {
            if (Has(text, @"следующ|дальше|вперёд|вперед")) return new VoiceIntent(VoiceIntentKind.Profile, Value: 1);
            if (Has(text, @"предыдущ|назад|прошлый")) return new VoiceIntent(VoiceIntentKind.Profile, Value: -1);
        }
        if (Has(text, @"\bмикс\w*"))
        {
            if (Has(text, @"зрител|аудитори|стрим|эфир")) return new VoiceIntent(VoiceIntentKind.Mix, Text: "audience");
            if (Has(text, @"себя|мой|мне|создател|криэйтор")) return new VoiceIntent(VoiceIntentKind.Mix, Text: "creator");
        }

        var all = Has(text, @"весь звук|всё|все звуки|общий звук|без звука совсем");
        if (Has(text, @"(выключи|отключи|заглуши|убери|заткни|мьют|без)\w* ?(весь |все |общий )?(звук|микрофон|игр|чат|музык|канал|систем|лини)") || Has(text, @"^без звука"))
            return all && channel is null ? new VoiceIntent(VoiceIntentKind.MuteAll) : new VoiceIntent(VoiceIntentKind.Mute, channel);
        if (Has(text, @"(включи|верни|вруби|размуть|включить)\w* ?(весь |все |общий )?(звук|микрофон|игр|чат|музык|канал|систем|лини)") || Has(text, @"^со звуком"))
            return all && channel is null ? new VoiceIntent(VoiceIntentKind.UnmuteAll) : new VoiceIntent(VoiceIntentKind.Unmute, channel);

        if (Has(text, @"громкост|звук|уровень") && number is { } n)
            return new VoiceIntent(VoiceIntentKind.SetVolume, channel, Math.Clamp(n, 0, 100));
        if (Has(text, @"^(поставь|сделай|установи)") && number is { } n2 && (channel is not null || Has(text, @"громк|звук")))
            return new VoiceIntent(VoiceIntentKind.SetVolume, channel, Math.Clamp(n2, 0, 100));

        if (Has(text, @"\bгромче|\bувелич|\bприбавь|\bпогромче|\bдобавь"))
            return new VoiceIntent(VoiceIntentKind.Louder, channel, number ?? (Has(text, @"чуть|немного|слегка") ? 3 : Has(text, @"сильно|намного|значительно") ? 15 : 7));
        if (Has(text, @"\bтише|\bуменьш|\bубавь|\bпотише|\bпонизь"))
            return new VoiceIntent(VoiceIntentKind.Quieter, channel, number ?? (Has(text, @"чуть|немного|слегка") ? 3 : Has(text, @"сильно|намного|значительно") ? 15 : 7));

        return new VoiceIntent(VoiceIntentKind.None);
    }

    private static string Normalize(string? phrase) =>
        Regex.Replace((phrase ?? "").ToLowerInvariant().Replace('ё', 'е'), @"[^\p{L}\p{N}\s%]", " ").Trim() is var t
            ? Regex.Replace(t, @"\s+", " ")
            : "";

    // «е» вместо «ё» уже заменено в тексте, поэтому и в образцах нужно писать через «е»
    private static bool Has(string text, string pattern) =>
        Regex.IsMatch(text, pattern.Replace('ё', 'е'), RegexOptions.CultureInvariant);

    private static string? FindChannel(string text)
    {
        foreach (var (pattern, channel, _) in ChannelWords)
            if (Regex.IsMatch(text, pattern.Replace('ё', 'е'), RegexOptions.CultureInvariant)) return channel;
        return null;
    }

    private static readonly Dictionary<string, int> Units = new()
    {
        ["ноль"] = 0, ["нуль"] = 0, ["один"] = 1, ["одна"] = 1, ["одну"] = 1, ["два"] = 2, ["две"] = 2, ["три"] = 3, ["четыре"] = 4,
        ["пять"] = 5, ["шесть"] = 6, ["семь"] = 7, ["восемь"] = 8, ["девять"] = 9, ["десять"] = 10, ["одиннадцать"] = 11,
        ["двенадцать"] = 12, ["тринадцать"] = 13, ["четырнадцать"] = 14, ["пятнадцать"] = 15, ["шестнадцать"] = 16,
        ["семнадцать"] = 17, ["восемнадцать"] = 18, ["девятнадцать"] = 19,
    };

    private static readonly Dictionary<string, int> Tens = new()
    {
        ["двадцать"] = 20, ["тридцать"] = 30, ["сорок"] = 40, ["пятьдесят"] = 50, ["шестьдесят"] = 60,
        ["семьдесят"] = 70, ["восемьдесят"] = 80, ["девяносто"] = 90, ["сто"] = 100,
    };

    /// <summary>Число из текста: цифры или слова от нуля до ста («сорок пять»). null, если числа нет.</summary>
    public static int? FindNumber(string text)
    {
        var digits = Regex.Match(text, @"\b(\d{1,3})\b");
        if (digits.Success) return int.Parse(digits.Groups[1].Value);

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            if (Tens.TryGetValue(words[i], out var tens))
            {
                if (i + 1 < words.Length && tens < 100 && Units.TryGetValue(words[i + 1], out var unit) && unit is >= 1 and <= 9) return tens + unit;
                return tens;
            }
            if (Units.TryGetValue(words[i], out var u)) return u;
        }
        return null;
    }
}
