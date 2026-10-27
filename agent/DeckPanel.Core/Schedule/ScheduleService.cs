using System.Globalization;

namespace DeckPanel.Core.Schedule;

/// <summary>
/// Список задач и вычисление, что пора запускать. Время местное; службу вызывает таймер агента раз в несколько секунд.
/// Задача срабатывает один раз в своё время и в течение «льготного окна»: если агент был выключен дольше, пропущенное не запускается.
/// </summary>
public sealed class ScheduleService
{
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(10);
    public const int MaxTasks = 100;
    public static readonly TimeSpan SnoozeLength = TimeSpan.FromMinutes(9);

    private readonly List<ScheduleTask> _tasks;
    private readonly object _lock = new();
    private readonly Action _persist;

    public ScheduleService(List<ScheduleTask> storage, Action persist)
    {
        _tasks = storage;
        _persist = persist;
    }

    public event Action? Changed;

    /// <summary>Будильник звонит сейчас (планшеты звонят, пока его не остановят или не отложат).</summary>
    public event Action<ScheduleTask>? AlarmStarted;
    public event Action<string>? AlarmStopped;
    private ScheduleTask? _active;

    public ScheduleTask? ActiveAlarm { get { lock (_lock) return _active?.Clone(); } }

    public void StartAlarm(ScheduleTask task)
    {
        lock (_lock) _active = task.Clone();
        AlarmStarted?.Invoke(task);
    }

    /// <summary>Останавливает звонок. Возвращает false, если сейчас ничего не звонит.</summary>
    public bool StopAlarm()
    {
        string? id;
        lock (_lock) { id = _active?.Id; _active = null; }
        if (id is null) return false;
        AlarmStopped?.Invoke(id);
        return true;
    }

    public IReadOnlyList<ScheduleTask> List()
    {
        lock (_lock) return _tasks.Select(t => t.Clone()).ToList();
    }

    public static bool TryParseTime(string? text, out TimeSpan time) =>
        TimeSpan.TryParseExact(text, @"hh\:mm", CultureInfo.InvariantCulture, out time) && time < TimeSpan.FromDays(1);

    /// <summary>Проверяет и нормализует задачу; бросает ArgumentException с понятным текстом.</summary>
    public static ScheduleTask Validate(ScheduleTask task)
    {
        task.Title = (task.Title ?? "").Trim();
        if (task.Title.Length > 80) task.Title = task.Title[..80];
        if (!TaskKinds.IsValid(task.Kind)) throw new ArgumentException("Неизвестный вид задачи");
        if (!TryParseTime(task.Time, out _)) throw new ArgumentException("Время указывается как ЧЧ:ММ");
        if (!Repeats.IsValid(task.Repeat)) throw new ArgumentException("Неизвестное повторение");
        if (task.Repeat == Repeats.Once)
        {
            if (!DateOnly.TryParseExact(task.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new ArgumentException("Для однократной задачи нужна дата");
        }
        else task.Date = null;
        if (task.Repeat == Repeats.Custom && (task.Days & 127) == 0) throw new ArgumentException("Выберите хотя бы один день недели");
        task.Days &= 127;
        if (task.Kind == TaskKinds.Command)
        {
            task.Command = (task.Command ?? "").Trim();
            if (task.Command.Length is 0 or > 200) throw new ArgumentException("Для команды нужна фраза до 200 символов");
        }
        else task.Command = null;
        if (task.Title.Length == 0) task.Title = task.Kind switch { TaskKinds.Alarm => "Будильник", TaskKinds.Command => task.Command ?? "Команда", _ => "Напоминание" };
        return task;
    }

    public ScheduleTask Upsert(ScheduleTask task)
    {
        Validate(task);
        lock (_lock)
        {
            var i = _tasks.FindIndex(t => t.Id == task.Id);
            if (i >= 0)
            {
                task.LastFired = _tasks[i].LastFired;                     // правка не должна сбрасывать защиту от повторов
                _tasks[i] = task;
            }
            else
            {
                if (_tasks.Count >= MaxTasks) throw new ArgumentException("Слишком много задач");
                if (string.IsNullOrWhiteSpace(task.Id)) task.Id = Guid.NewGuid().ToString("N");
                _tasks.Add(task);
            }
        }
        Save();
        return task.Clone();
    }

    public bool Delete(string id)
    {
        bool removed;
        lock (_lock) removed = _tasks.RemoveAll(t => t.Id == id) > 0;
        if (removed) Save();
        return removed;
    }

    /// <summary>Удаляет все задачи вида kind (например, «отмени будильники»). Возвращает число удалённых.</summary>
    public int DeleteKind(string kind)
    {
        int n;
        lock (_lock) n = _tasks.RemoveAll(t => t.Kind == kind);
        if (n > 0) Save();
        return n;
    }

    public bool Snooze(string id, DateTimeOffset now)
    {
        lock (_lock)
        {
            var t = _tasks.FirstOrDefault(x => x.Id == id);
            if (t is null) return false;
            t.SnoozedUntil = now + SnoozeLength;
        }
        Save();
        return true;
    }

    private void Save() { _persist(); Changed?.Invoke(); }

    public static bool RunsOn(ScheduleTask t, DateOnly day) => t.Repeat switch
    {
        Repeats.Once => t.Date == day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Repeats.Daily => true,
        Repeats.Weekdays => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
        Repeats.Weekends => day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday,
        Repeats.Custom => (t.Days & ScheduleTask.DayBit(day.DayOfWeek)) != 0,
        _ => false,
    };

    /// <summary>Задачи, которым пора сработать. Помечает их выполненными (однократные выключаются) и сохраняет.</summary>
    public IReadOnlyList<ScheduleTask> TakeDue(DateTime nowLocal, DateTimeOffset nowOffset)
    {
        var due = new List<ScheduleTask>();
        lock (_lock)
        {
            foreach (var t in _tasks.Where(t => t.Enabled))
            {
                if (t.SnoozedUntil is { } snooze)
                {
                    if (nowOffset >= snooze) { t.SnoozedUntil = null; due.Add(t.Clone()); }
                    continue;
                }
                if (!TryParseTime(t.Time, out var time)) continue;
                var today = DateOnly.FromDateTime(nowLocal);
                if (!RunsOn(t, today)) continue;
                var planned = today.ToDateTime(TimeOnly.FromTimeSpan(time));
                if (nowLocal < planned || nowLocal - planned > Grace) continue;
                var key = planned.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                if (t.LastFired == key) continue;
                t.LastFired = key;
                if (t.Repeat == Repeats.Once) t.Enabled = false;
                due.Add(t.Clone());
            }
        }
        if (due.Count > 0) Save();
        return due;
    }

    /// <summary>Ближайшие срабатывания включённых задач (для отображения на планшете), по возрастанию времени, на неделю вперёд.</summary>
    public IReadOnlyList<(ScheduleTask Task, DateTime At)> Upcoming(DateTime nowLocal, int count = 8)
    {
        var result = new List<(ScheduleTask, DateTime)>();
        ScheduleTask[] tasks;
        lock (_lock) tasks = _tasks.Where(t => t.Enabled).Select(t => t.Clone()).ToArray();
        foreach (var t in tasks)
        {
            if (!TryParseTime(t.Time, out var time)) continue;
            for (var d = 0; d < 8; d++)
            {
                var day = DateOnly.FromDateTime(nowLocal).AddDays(d);
                if (!RunsOn(t, day)) continue;
                var at = day.ToDateTime(TimeOnly.FromTimeSpan(time));
                if (at < nowLocal - TimeSpan.FromMinutes(1)) continue;
                if (t.LastFired == at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)) continue;
                result.Add((t, at)); break;
            }
        }
        return result.OrderBy(r => r.Item2).Take(count).ToList();
    }
}
