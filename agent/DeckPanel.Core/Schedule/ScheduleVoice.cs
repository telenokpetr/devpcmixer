using System.Globalization;
using System.Text.RegularExpressions;

namespace DeckPanel.Core.Schedule;

public sealed record ParsedTask(string Kind, string Time, string? Date, string Repeat, string Title);

/// <summary>
/// Разбор голосовых просьб планировщика: «поставь будильник на семь тридцать», «напомни через двадцать минут выпить воду»,
/// «напомни завтра в девять позвонить маме», «будильник каждый день в семь». Время местное.
/// </summary>
public static class ScheduleVoice
{
    private static readonly Dictionary<string, int> Units = new()
    {
        ["ноль"] = 0, ["нуль"] = 0, ["час"] = 1, ["один"] = 1, ["одна"] = 1, ["два"] = 2, ["две"] = 2, ["три"] = 3, ["четыре"] = 4, ["пять"] = 5,
        ["шесть"] = 6, ["семь"] = 7, ["восемь"] = 8, ["девять"] = 9, ["десять"] = 10, ["одиннадцать"] = 11, ["двенадцать"] = 12,
        ["тринадцать"] = 13, ["четырнадцать"] = 14, ["пятнадцать"] = 15, ["шестнадцать"] = 16, ["семнадцать"] = 17, ["восемнадцать"] = 18,
        ["девятнадцать"] = 19,
    };

    private static readonly Dictionary<string, int> Tens = new()
    {
        ["двадцать"] = 20, ["тридцать"] = 30, ["сорок"] = 40, ["пятьдесят"] = 50,
    };

    private static string Normalize(string phrase) =>
        Regex.Replace(Regex.Replace(phrase.ToLowerInvariant().Replace('ё', 'е'), @"[^\p{L}\p{N}\s:]", " "), @"\s+", " ").Trim();

    /// <summary>Число из слов или цифр начиная с позиции i: «двадцать пять» → 25. Возвращает число слов, которые заняло.</summary>
    private static int ReadNumber(string[] w, int i, out int value)
    {
        value = 0;
        if (i >= w.Length) return 0;
        if (int.TryParse(w[i], NumberStyles.None, CultureInfo.InvariantCulture, out var digits)) { value = digits; return 1; }
        if (Tens.TryGetValue(w[i], out var tens))
        {
            value = tens;
            if (i + 1 < w.Length && Units.TryGetValue(w[i + 1], out var u) && u is >= 1 and <= 9) { value += u; return 2; }
            return 1;
        }
        if (Units.TryGetValue(w[i], out var unit) && w[i] != "час") { value = unit; return 1; }
        return 0;
    }

    public static bool IsAlarmPhrase(string phrase) => Regex.IsMatch(Normalize(phrase), @"будильник|разбуди");
    public static bool IsReminderPhrase(string phrase) => Regex.IsMatch(Normalize(phrase), @"^(поставь |создай |добавь )?(напомни|напомнить|напоминани)");

    public static ParsedTask? Parse(string phrase, DateTime now)
    {
        var text = Normalize(phrase);
        var alarm = IsAlarmPhrase(text);
        if (!alarm && !IsReminderPhrase(text)) return null;
        var kind = alarm ? TaskKinds.Alarm : TaskKinds.Reminder;
        var w = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

        // повторение
        var repeat = Repeats.Once;
        if (Regex.IsMatch(text, @"каждый день|ежедневно|каждое утро")) repeat = Repeats.Daily;
        else if (Regex.IsMatch(text, @"по будням|в будни|по рабочим")) repeat = Repeats.Weekdays;
        else if (Regex.IsMatch(text, @"по выходным|в выходные")) repeat = Repeats.Weekends;
        w.RemoveAll(x => x is "каждый" or "день" or "ежедневно" or "будням" or "будни" or "выходным" or "выходные" or "рабочим");

        int? dayOffset = null;
        var removeIdx = new HashSet<int>();
        for (var i = 0; i < w.Count; i++)
        {
            if (w[i] == "завтра") { dayOffset = 1; removeIdx.Add(i); }
            else if (w[i] == "послезавтра") { dayOffset = 2; removeIdx.Add(i); }
            else if (w[i] == "сегодня") { dayOffset = 0; removeIdx.Add(i); }
        }

        DateTime? at = null;
        var words = w.ToArray();

        // «через N минут/часов», «через полчаса», «через час»
        for (var i = 0; i < words.Length && at is null; i++)
        {
            if (words[i] != "через") continue;
            var j = i + 1;
            if (j < words.Length && words[j] == "полчаса") { at = now.AddMinutes(30); removeIdx.UnionWith(new[] { i, j }); break; }
            if (j < words.Length && words[j] == "час") { at = now.AddHours(1); removeIdx.UnionWith(new[] { i, j }); break; }
            var used = ReadNumber(words, j, out var n);
            if (used == 0 || j + used >= words.Length + 0 && j + used > words.Length) continue;
            var unit = j + used < words.Length ? words[j + used] : "";
            if (Regex.IsMatch(unit, @"^мин")) at = now.AddMinutes(n);
            else if (Regex.IsMatch(unit, @"^час")) at = now.AddHours(n);
            else if (Regex.IsMatch(unit, @"^сек")) at = now.AddSeconds(n);
            else continue;
            for (var k = i; k <= j + used; k++) removeIdx.Add(k);
        }

        // «в 7:30», «в семь тридцать», «на восемь утра», «в полдень»
        if (at is null)
        {
            for (var i = 0; i < words.Length && at is null; i++)
            {
                if (words[i] is not ("в" or "на" or "к")) continue;
                var j = i + 1;
                if (j >= words.Length) continue;
                int hour, minute = 0, used;
                var clock = Regex.Match(words[j], @"^(\d{1,2}):(\d{2})$");
                if (clock.Success) { hour = int.Parse(clock.Groups[1].Value); minute = int.Parse(clock.Groups[2].Value); used = 1; }
                else if (words[j] == "полдень") { hour = 12; used = 1; }
                else if (words[j] == "полночь") { hour = 0; used = 1; }
                else
                {
                    used = ReadNumber(words, j, out hour);
                    if (used == 0) continue;
                    var next = j + used;
                    // минуты: «тридцать», «пятнадцать», «ноль пять», «ноль ноль»
                    if (next < words.Length)
                    {
                        if (words[next] == "ноль" || words[next] == "нуль")
                        {
                            var m2 = ReadNumber(words, next + 1, out var mm);
                            if (m2 > 0) { minute = mm; used += 1 + m2; } else { used += 1; }
                        }
                        else
                        {
                            var m = ReadNumber(words, next, out var mm);
                            if (m > 0 && mm is >= 10 and <= 59) { minute = mm; used += m; }
                        }
                    }
                }
                var after = j + used < words.Length ? words[j + used] : "";
                if (after is "вечера" or "дня") { if (hour is >= 1 and < 12) hour += 12; used++; }
                else if (after is "утра" or "ночи") { if (hour == 12) hour = 0; used++; }
                if (hour > 23 || minute > 59) continue;
                var day = DateOnly.FromDateTime(now).AddDays(dayOffset ?? 0);
                var candidate = day.ToDateTime(new TimeOnly(hour, minute));
                if (dayOffset is null && candidate <= now) candidate = candidate.AddDays(1);     // «в семь» после семи — завтра
                at = candidate;
                for (var k = i; k < j + used; k++) removeIdx.Add(k);
            }
        }
        if (at is null) return null;

        var title = string.Join(' ', words.Where((_, idx) => !removeIdx.Contains(idx))
            .Where(x => !Regex.IsMatch(x, @"^(поставь|поставить|создай|добавь|напомни|напомнить|напоминание|будильник|будильника|разбуди|меня|мне|пожалуйста|что|чтобы)$")));
        if (alarm) title = title.Length == 0 ? "Будильник" : title;
        var date = repeat == Repeats.Once ? DateOnly.FromDateTime(at.Value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
        return new ParsedTask(kind, at.Value.ToString("HH:mm", CultureInfo.InvariantCulture), date, repeat, title);
    }

    public static string Spoken(ParsedTask t, DateTime now)
    {
        var when = t.Repeat switch
        {
            Repeats.Daily => $"каждый день в {t.Time}",
            Repeats.Weekdays => $"по будням в {t.Time}",
            Repeats.Weekends => $"по выходным в {t.Time}",
            _ => t.Date == DateOnly.FromDateTime(now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ? $"сегодня в {t.Time}"
                : t.Date == DateOnly.FromDateTime(now.AddDays(1)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ? $"завтра в {t.Time}" : $"{t.Date} в {t.Time}",
        };
        return t.Kind == TaskKinds.Alarm ? $"Будильник {when}" : $"Напомню {when}: {t.Title}";
    }
}
