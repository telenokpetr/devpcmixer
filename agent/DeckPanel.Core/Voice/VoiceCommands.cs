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
    MediaPause,     // пауза | поставь на паузу | останови музыку
    MediaPlay,      // продолжи | сними с паузы | возобнови
    MediaNext,      // следующий трек
    MediaPrev,      // предыдущий трек
    Weather,        // какая погода | что на улице
    Status,         // температура процессора | загрузка видеокарты | сколько памяти | скорость интернета | места на диске (Text: cpu_temp, ...)
    ObsStream,      // начни | останови стрим (Value: 1 или 0)
    ObsRecord,      // начни | останови запись (Value: 1 или 0)
    ObsScene,       // сцена <название> (Text: название)
    PrimaryMonitor,   // сделай основным второй монитор | смени основной монитор (Value: номер или 0 = следующий)
    IdentifyMonitors, // покажи номера мониторов
    MatchBrightness,  // выровняй яркость
    Brightness,     // яркость монитора 50 | яркость основного монитора 30 (Value: процент, Text: all|primary|secondary)
    BrightnessStep, // ярче | темнее | чуть ярче на десять (Value: со знаком, Text: цель)
    Contrast,       // контраст 60
    MonitorInput,   // переключи вход на HDMI (Text: hdmi|displayport|dvi|vga|usbc, Value: номер или 0)
    ImagePreset,    // режим кино | пресет ночь (Text: название)
    ScheduleAdd,    // поставь будильник на семь тридцать | напомни через двадцать минут выпить воду (Text: фраза)
    ScheduleList,   // что запланировано | какие будильники
    ScheduleClear,  // отмени будильники | отмени напоминания (Text: alarm или reminder)
    AlarmStop,      // стоп | выключи будильник, пока он звонит
    AlarmSnooze,    // отложи будильник | ещё пять минут
    AlertAck,       // отключи уведомление | сними уведомление | я прочитал
    MicPreset,      // микрофон стрим | звонок | подкаст | чистый (Text: набор)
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

        // Несколько мониторов: основной монитор, номера на экранах и выравнивание яркости
        if (Has(text, @"(сделай|поставь|назначь|смени|переключи)\w* (на )?(основн|главн)\w*( монитор| экран)?") || Has(text, @"основн\w* (монитор|экран)\w* (на )?(втор|трет|перв|следующ)"))
        {
            var which = Has(text, @"перв") ? 1 : Has(text, @"втор") ? 2 : Has(text, @"трет") ? 3 : Has(text, @"четв") ? 4 : number ?? 0;
            return new VoiceIntent(VoiceIntentKind.PrimaryMonitor, Value: which);
        }
        if (Has(text, @"(покажи|показать|выведи|включи)\w* (номера|номер) (мониторов|экранов)|идентифицир\w* (монитор|экран)|какой (это )?монитор|пронумеруй")) return new VoiceIntent(VoiceIntentKind.IdentifyMonitors);
        if (Has(text, @"(выровняй|уравняй|выравняй|синхронизируй)\w* яркост|одинаков\w* яркост")) return new VoiceIntent(VoiceIntentKind.MatchBrightness);

        // Изображение мониторов: яркость, контраст, вход, пресеты (как в BetterDisplay и DisplayBuddy)
        var monitorTarget = Has(text, @"основн|главн") ? "primary" : Has(text, @"втор|внешн|телевизор") ? "secondary" : "all";
        if (Has(text, @"яркост") && number is { } bright && !Has(text, @"ярче|темнее|убавь|прибавь|добавь|уменьши|увеличь"))
            return new VoiceIntent(VoiceIntentKind.Brightness, Value: Math.Clamp(bright, 0, 100), Text: monitorTarget);
        if (Has(text, @"\bярче|\bпоярче|\bтемнее|\bпотемнее|(убавь|прибавь|добавь|уменьши|увеличь|приглуши)\w* яркост"))
        {
            var up = Has(text, @"ярче|поярче|прибавь|добавь|увеличь");
            var step = number ?? (Has(text, @"чуть|немного|слегка") ? 5 : Has(text, @"сильно|намного") ? 25 : 10);
            return new VoiceIntent(VoiceIntentKind.BrightnessStep, Value: up ? step : -step, Text: monitorTarget);
        }
        if (Has(text, @"контраст") && number is { } contrast) return new VoiceIntent(VoiceIntentKind.Contrast, Value: Math.Clamp(contrast, 0, 100), Text: monitorTarget);
        if (Has(text, @"\bвход\w*|(переключи|смени|поставь)\w* (монитор|экран)\w* на") && Has(text, @"hdmi|хдми|эйчдиэмай|display ?port|дисплей ?порт|\bdp\b|dvi|дви|vga|вга|usb ?c|юсб|тайп ?си"))
        {
            var kind = Has(text, @"hdmi|хдми|эйчдиэмай") ? "hdmi" : Has(text, @"display ?port|дисплей ?порт|\bdp\b") ? "displayport" : Has(text, @"dvi|дви") ? "dvi" : Has(text, @"vga|вга") ? "vga" : "usbc";
            return new VoiceIntent(VoiceIntentKind.MonitorInput, Value: number ?? 0, Text: kind);
        }
        var presetMatch = Regex.Match(text, @"^(?:включи |поставь |активируй )?(?:режим|пресет)(?: изображени\w*)? (.+)$");
        if (presetMatch.Success && !Has(text, @"экран|дублир|расшир|только")) return new VoiceIntent(VoiceIntentKind.ImagePreset, Text: presetMatch.Groups[1].Value.Trim());

        // Планировщик: будильники, напоминания и список задач
        if (Has(text, @"^(отложи|отодвинь)\w*|^еще (пять|5|десять) минут|дай (мне )?поспать|^подожди (пять|5) минут"))
            return new VoiceIntent(VoiceIntentKind.AlarmSnooze);
        if (Has(text, @"(отмени|удали|убери|сотри)\w* (все |мои )?будильник")) return new VoiceIntent(VoiceIntentKind.ScheduleClear, Text: "alarm");
        if (Has(text, @"(отмени|удали|убери|сотри|очисти)\w* (все |мои )?напоминани") && !Has(text, @"часах|часов|экран")) return new VoiceIntent(VoiceIntentKind.ScheduleClear, Text: "reminder");
        if (Has(text, @"^(стоп|хватит|тихо|замолчи)( будильник)?$|(выключи|отключи|останови|заглуши)\w* (этот )?(будильник|звонок)|я проснулся|я встал"))
            return new VoiceIntent(VoiceIntentKind.AlarmStop);
        if (Has(text, @"что запланировано|что у меня запланировано|какие (у меня )?(будильники|напоминания|задачи)|когда (мой )?(будильник|напоминание)|покажи расписание|мои (будильники|напоминания)|когда следующее напоминание"))
            return new VoiceIntent(VoiceIntentKind.ScheduleList);
        if (Has(text, @"будильник|разбуди|напомни|напоминани") && !Has(text, @"(на|с) (часах|часов|экране)")) return new VoiceIntent(VoiceIntentKind.ScheduleAdd, Text: phrase ?? "");

        // Уведомления на часах (предупреждения Фродо): снять знак и баннеры на всех планшетах
        if (Has(text, @"(отключи|выключи|сними|убери|отмени|закрой|скрой)\w* (это |все |мое |моё )?(уведомлени|предупреждени|напоминани\w* (на|с) час|восклицательн)|я прочитал|я увидел|принято|хватит напоминать|хватит пищать"))
            return new VoiceIntent(VoiceIntentKind.AlertAck);

        // Погода и состояние ПК: вопросы, на которые помощник отвечает числами
        if (Has(text, @"погод|что на улиц|сколько градусов на улиц|какая температура на улиц|на улице (тепло|холодно)|нужен ли зонт|будет ли дожд"))
            return new VoiceIntent(VoiceIntentKind.Weather);
        if (Has(text, @"температур\w* (процессор|цп|cpu)|(процессор|цп) (горяч|греет|перегре)")) return new VoiceIntent(VoiceIntentKind.Status, Text: "cpu_temp");
        if (Has(text, @"температур\w* (видеокарт|гпу|gpu)|(видеокарт|гпу) (горяч|греет|перегре)")) return new VoiceIntent(VoiceIntentKind.Status, Text: "gpu_temp");
        if (Has(text, @"(загрузк|нагрузк)\w* (процессор|цп|cpu)|насколько загружен процессор")) return new VoiceIntent(VoiceIntentKind.Status, Text: "cpu_load");
        if (Has(text, @"(загрузк|нагрузк)\w* (видеокарт|гпу|gpu)|насколько загружена видеокарт")) return new VoiceIntent(VoiceIntentKind.Status, Text: "gpu_load");
        if (Has(text, @"(сколько|много|мало).*(памяти|оперативк|озу)|(памят|оперативк|озу)\w* (свобод|занят|осталось)|загрузк\w* памяти")) return new VoiceIntent(VoiceIntentKind.Status, Text: "ram");
        if (Has(text, @"скорост\w* (интернет|сети|скачивани)|насколько быстр\w* интернет|как интернет")) return new VoiceIntent(VoiceIntentKind.Status, Text: "net");
        if (Has(text, @"(сколько|мало|много).*(места|свободно).*диск|места на диске|диск (заполнен|забит)")) return new VoiceIntent(VoiceIntentKind.Status, Text: "disk");

        // OBS: «начни» и «останови» считаются от текущего состояния, повторная команда ничего не ломает
        if (Has(text, @"(запусти|начни|включи|стартуй|пусти) (трансляци|стрим|эфир)")) return new VoiceIntent(VoiceIntentKind.ObsStream, Value: 1);
        if (Has(text, @"(останови|заверши|выключи|прекрати|закончи) (трансляци|стрим|эфир)")) return new VoiceIntent(VoiceIntentKind.ObsStream, Value: 0);
        if (Has(text, @"(запусти|начни|включи|стартуй) запис")) return new VoiceIntent(VoiceIntentKind.ObsRecord, Value: 1);
        if (Has(text, @"(останови|заверши|выключи|прекрати|закончи) запис")) return new VoiceIntent(VoiceIntentKind.ObsRecord, Value: 0);
        var scene = Regex.Match(text, @"\bсцен\w*\s+(.+)$");
        if (scene.Success && Has(text, @"^(переключи|включи|покажи|поставь|выбери|сцена)")) return new VoiceIntent(VoiceIntentKind.ObsScene, Text: scene.Groups[1].Value.Trim());

        // Наборы обработки микрофона
        if (Has(text, @"микрофон|обработк|шумодав|шумоподавл"))
        {
            var preset = Has(text, @"стрим") ? "stream" : Has(text, @"звонок|созвон|звонк") ? "call" : Has(text, @"подкаст") ? "podcast" : Has(text, @"чист|без обработк|по умолчанию") ? "clean" : null;
            if (preset is not null) return new VoiceIntent(VoiceIntentKind.MicPreset, Text: preset);
        }

        // Плеер: «включи музыку» остаётся включением звука музыки, поэтому для запуска нужны «продолжи», «сними с паузы», «воспроизведи»
        if (Has(text, @"следующ\w* (трек|песн|композици|клип|видео)|пропусти (трек|песн|композици)|переключи (трек|песн)|дальше (трек|песн)")) return new VoiceIntent(VoiceIntentKind.MediaNext);
        if (Has(text, @"предыдущ\w* (трек|песн|композици|клип|видео)|прошл\w* (трек|песн|композици)|верни (трек|песн)|назад (трек|песн)")) return new VoiceIntent(VoiceIntentKind.MediaPrev);
        if (Has(text, @"сними с паузы|\bпродолж\w*|возобнов\w*|\bвоспроизведи\b|включи (воспроизведение|плеер)|играй дальше")) return new VoiceIntent(VoiceIntentKind.MediaPlay);
        if (Has(text, @"\bпауз\w*|приостанов\w*|останови (музык|видео|воспроизведени|плеер|трек|песн)|стоп музык")) return new VoiceIntent(VoiceIntentKind.MediaPause);

        if (Has(text, @"(запри|заблокируй|зафиксируй|держи) (мышь|курсор)")) return new VoiceIntent(VoiceIntentKind.LockMouse);
        if (Has(text, @"(отпусти|разблокируй|освободи|сними замок|сними блокировку)\w*( (мышь|курсор))?") && Has(text, @"мышь|курсор|замок|блокиров"))
            return new VoiceIntent(VoiceIntentKind.UnlockMouse);
        if (Has(text, @"(чёрный|черный|выключи|погаси|затемни)\w*( \w+)? (экран|монитор)") && !Has(text, @"режим"))
        {
            // «выключи второй монитор» / «чёрный экран третьего»: номер в порядке списка панели, без уточнения — второй
            var which = Has(text, @"перв|основн|главн") ? 1 : Has(text, @"втор|внешн") ? 2 : Has(text, @"трет") ? 3 : Has(text, @"четв") ? 4 : number ?? 2;
            return new VoiceIntent(VoiceIntentKind.BlackScreen, Value: Math.Clamp(which, 1, 8));
        }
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
