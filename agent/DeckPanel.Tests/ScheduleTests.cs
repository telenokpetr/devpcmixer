using DeckPanel.Core.Schedule;

namespace DeckPanel.Tests;

public class ScheduleTests
{
    private static ScheduleService Create(out List<ScheduleTask> storage, out Func<int> saves)
    {
        storage = new List<ScheduleTask>();
        var count = 0;
        saves = () => count;
        return new ScheduleService(storage, () => count++);
    }

    private static readonly DateTime Monday9 = new(2026, 10, 26, 9, 0, 0);          // понедельник

    [Fact]
    public void Validation_rejects_bad_input_and_fills_defaults()
    {
        var service = Create(out _, out _);
        Assert.Throws<ArgumentException>(() => service.Upsert(new ScheduleTask { Time = "25:00" }));
        Assert.Throws<ArgumentException>(() => service.Upsert(new ScheduleTask { Time = "07:30", Repeat = Repeats.Once }));          // нет даты
        Assert.Throws<ArgumentException>(() => service.Upsert(new ScheduleTask { Time = "07:30", Repeat = Repeats.Custom, Days = 0 }));
        Assert.Throws<ArgumentException>(() => service.Upsert(new ScheduleTask { Time = "07:30", Kind = TaskKinds.Command, Repeat = Repeats.Daily, Command = " " }));
        var alarm = service.Upsert(new ScheduleTask { Time = "07:30", Kind = TaskKinds.Alarm, Repeat = Repeats.Daily, Title = "" });
        Assert.Equal("Будильник", alarm.Title);
    }

    [Fact]
    public void Daily_alarm_fires_once_per_day_inside_the_grace_window()
    {
        var service = Create(out _, out var saves);
        service.Upsert(new ScheduleTask { Time = "07:30", Kind = TaskKinds.Alarm, Repeat = Repeats.Daily });
        var day = new DateTime(2026, 10, 26);
        var at = (int h, int m, int s = 0) => day.AddHours(h).AddMinutes(m).AddSeconds(s);

        Assert.Empty(service.TakeDue(at(7, 29, 59), DateTimeOffset.UtcNow));
        Assert.Single(service.TakeDue(at(7, 30), DateTimeOffset.UtcNow));
        Assert.Empty(service.TakeDue(at(7, 31), DateTimeOffset.UtcNow));                          // второй раз не сработает
        Assert.Single(service.TakeDue(at(7, 30).AddDays(1), DateTimeOffset.UtcNow));             // на следующий день снова
        Assert.Empty(service.TakeDue(at(7, 30).AddDays(2).AddMinutes(11), DateTimeOffset.UtcNow)); // пропущено дольше окна
        Assert.True(saves() >= 3);
    }

    [Fact]
    public void One_shot_task_switches_itself_off_and_weekdays_skip_weekends()
    {
        var service = Create(out var storage, out _);
        service.Upsert(new ScheduleTask { Time = "09:00", Repeat = Repeats.Once, Date = "2026-10-26", Title = "Позвонить" });
        service.Upsert(new ScheduleTask { Time = "09:00", Repeat = Repeats.Weekdays, Title = "Планёрка" });

        Assert.Equal(2, service.TakeDue(Monday9, DateTimeOffset.UtcNow).Count);
        Assert.False(storage.First(t => t.Title == "Позвонить").Enabled);
        Assert.True(storage.First(t => t.Title == "Планёрка").Enabled);
        Assert.Empty(service.TakeDue(new DateTime(2026, 10, 31, 9, 0, 0), DateTimeOffset.UtcNow));    // суббота
    }

    [Fact]
    public void Custom_days_use_the_weekday_mask()
    {
        var mask = ScheduleTask.DayBit(DayOfWeek.Monday) | ScheduleTask.DayBit(DayOfWeek.Sunday);
        Assert.Equal(1 | 64, mask);
        var t = new ScheduleTask { Repeat = Repeats.Custom, Days = mask };
        Assert.True(ScheduleService.RunsOn(t, new DateOnly(2026, 10, 26)));     // понедельник
        Assert.False(ScheduleService.RunsOn(t, new DateOnly(2026, 10, 27)));    // вторник
        Assert.True(ScheduleService.RunsOn(t, new DateOnly(2026, 11, 1)));      // воскресенье
    }

    [Fact]
    public void Snooze_postpones_and_fires_again()
    {
        var service = Create(out _, out _);
        var task = service.Upsert(new ScheduleTask { Time = "07:30", Kind = TaskKinds.Alarm, Repeat = Repeats.Daily });
        var now = new DateTimeOffset(2026, 10, 26, 7, 30, 0, TimeSpan.Zero);
        Assert.Single(service.TakeDue(new DateTime(2026, 10, 26, 7, 30, 0), now));
        Assert.True(service.Snooze(task.Id, now));
        Assert.Empty(service.TakeDue(new DateTime(2026, 10, 26, 7, 35, 0), now.AddMinutes(5)));
        Assert.Single(service.TakeDue(new DateTime(2026, 10, 26, 7, 40, 0), now.AddMinutes(9)));
    }

    [Fact]
    public void Upcoming_lists_next_runs_in_order_and_edit_keeps_the_fired_mark()
    {
        var service = Create(out _, out _);
        service.Upsert(new ScheduleTask { Time = "18:00", Repeat = Repeats.Daily, Title = "Вечер" });
        var alarm = service.Upsert(new ScheduleTask { Time = "07:30", Kind = TaskKinds.Alarm, Repeat = Repeats.Daily });
        var next = service.Upcoming(new DateTime(2026, 10, 26, 8, 0, 0));
        Assert.Equal(new[] { "Вечер", "Будильник" }, next.Select(n => n.Task.Title));
        Assert.Equal(new DateTime(2026, 10, 27, 7, 30, 0), next[1].At);

        alarm.Title = "Подъём";
        Assert.Equal("Подъём", service.Upsert(alarm).Title);
        Assert.True(service.Delete(alarm.Id));
        Assert.Single(service.List());
    }

    [Theory]
    [InlineData("поставь будильник на семь тридцать", "alarm", "07:30", "Будильник")]
    [InlineData("будильник на 7:30", "alarm", "07:30", "Будильник")]
    [InlineData("разбуди меня в восемь утра", "alarm", "08:00", "Будильник")]
    [InlineData("поставь будильник на девять вечера", "alarm", "21:00", "Будильник")]
    [InlineData("будильник на семь ноль пять", "alarm", "07:05", "Будильник")]
    [InlineData("напомни в полдень позвонить маме", "reminder", "12:00", "позвонить маме")]
    public void Voice_absolute_times(string phrase, string kind, string time, string title)
    {
        var parsed = ScheduleVoice.Parse(phrase, new DateTime(2026, 10, 26, 6, 0, 0));
        Assert.NotNull(parsed);
        Assert.Equal(kind, parsed!.Kind);
        Assert.Equal(time, parsed.Time);
        Assert.Equal(title, parsed.Title);
    }

    [Fact]
    public void Voice_relative_and_dated_phrases()
    {
        var now = new DateTime(2026, 10, 26, 9, 0, 0);
        var soon = ScheduleVoice.Parse("напомни через двадцать минут выпить воду", now)!;
        Assert.Equal("09:20", soon.Time);
        Assert.Equal("выпить воду", soon.Title);
        Assert.Equal("2026-10-26", soon.Date);

        var half = ScheduleVoice.Parse("напомни через полчаса выключить духовку", now)!;
        Assert.Equal("09:30", half.Time);

        var tomorrow = ScheduleVoice.Parse("напомни завтра в девять тридцать позвонить маме", now)!;
        Assert.Equal("2026-10-27", tomorrow.Date);
        Assert.Equal("09:30", tomorrow.Time);
        Assert.Equal("позвонить маме", tomorrow.Title);

        var daily = ScheduleVoice.Parse("поставь будильник каждый день в семь", now)!;
        Assert.Equal(Repeats.Daily, daily.Repeat);
        Assert.Null(daily.Date);
        Assert.Equal("07:00", daily.Time);

        var past = ScheduleVoice.Parse("будильник на восемь", now)!;                // восемь уже прошло: завтра
        Assert.Equal("2026-10-27", past.Date);
    }

    [Theory]
    [InlineData("громкость игры тридцать")]
    [InlineData("какая погода")]
    [InlineData("будильник")]                                                   // без времени
    public void Voice_ignores_other_phrases(string phrase) => Assert.Null(ScheduleVoice.Parse(phrase, new DateTime(2026, 10, 26, 6, 0, 0)));
}
