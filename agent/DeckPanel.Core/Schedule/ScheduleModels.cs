namespace DeckPanel.Core.Schedule;

public static class TaskKinds
{
    public const string Alarm = "alarm";          // будильник: звонит на планшете, пока не остановят
    public const string Reminder = "reminder";    // напоминание: баннер и сигнал на планшете
    public const string Command = "command";      // голосовая команда DeckPanel по расписанию («режим экранов только основной»)
    public static bool IsValid(string? kind) => kind is Alarm or Reminder or Command;
}

public static class Repeats
{
    public const string Once = "once";
    public const string Daily = "daily";
    public const string Weekdays = "weekdays";
    public const string Weekends = "weekends";
    public const string Custom = "custom";        // дни из маски Days
    public static bool IsValid(string? repeat) => repeat is Once or Daily or Weekdays or Weekends or Custom;
}

/// <summary>Задача планировщика. Время местное. Days: понедельник = 1, вторник = 2, … воскресенье = 64.</summary>
public sealed class ScheduleTask
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Kind { get; set; } = TaskKinds.Reminder;
    public string Time { get; set; } = "08:00";               // ЧЧ:ММ
    public string? Date { get; set; }                         // гггг-мм-дд, для однократных
    public string Repeat { get; set; } = Repeats.Once;
    public int Days { get; set; }
    public string? Command { get; set; }                      // фраза для kind = command
    public bool Enabled { get; set; } = true;
    public string? LastFired { get; set; }                    // «гггг-мм-дд ЧЧ:ММ» последнего срабатывания: защита от повторов
    public DateTimeOffset? SnoozedUntil { get; set; }         // отложенный будильник

    public static int DayBit(DayOfWeek day) => 1 << (((int)day + 6) % 7);   // Monday = 1 … Sunday = 64

    public ScheduleTask Clone() => (ScheduleTask)MemberwiseClone();
}
