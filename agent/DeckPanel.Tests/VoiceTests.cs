using DeckPanel.Core.Voice;
using Xunit;

namespace DeckPanel.Tests;

public class VoiceTests
{
    [Theory]
    [InlineData("громкость игры 30", VoiceIntentKind.SetVolume, "game", 30)]
    [InlineData("Громкость чата сорок пять процентов", VoiceIntentKind.SetVolume, "chat", 45)]
    [InlineData("громкость 70", VoiceIntentKind.SetVolume, null, 70)]
    [InlineData("поставь музыку на пятьдесят", VoiceIntentKind.SetVolume, "music", 50)]
    [InlineData("громкость микрофона сто", VoiceIntentKind.SetVolume, "mic", 100)]
    [InlineData("громкость 250", VoiceIntentKind.SetVolume, null, 100)]
    [InlineData("тише", VoiceIntentKind.Quieter, null, 7)]
    [InlineData("чуть громче", VoiceIntentKind.Louder, null, 3)]
    [InlineData("сильно тише игру", VoiceIntentKind.Quieter, "game", 15)]
    [InlineData("громче музыку на десять", VoiceIntentKind.Louder, "music", 10)]
    public void Volume_commands(string phrase, VoiceIntentKind kind, string? channel, int value)
    {
        var intent = VoiceCommands.Parse(phrase);
        Assert.Equal(kind, intent.Kind);
        Assert.Equal(channel, intent.Channel);
        Assert.Equal(value, intent.Value);
    }

    [Theory]
    [InlineData("выключи звук", VoiceIntentKind.Mute, null)]
    [InlineData("выключи микрофон", VoiceIntentKind.Mute, "mic")]
    [InlineData("включи микрофон", VoiceIntentKind.Unmute, "mic")]
    [InlineData("выключи звук игры", VoiceIntentKind.Mute, "game")]
    [InlineData("включи звук", VoiceIntentKind.Unmute, null)]
    [InlineData("выключи весь звук", VoiceIntentKind.MuteAll, null)]
    [InlineData("включи весь звук", VoiceIntentKind.UnmuteAll, null)]
    public void Mute_commands(string phrase, VoiceIntentKind kind, string? channel)
    {
        var intent = VoiceCommands.Parse(phrase);
        Assert.Equal(kind, intent.Kind);
        Assert.Equal(channel, intent.Channel);
    }

    [Theory]
    [InlineData("режим экранов расширение", "extend")]
    [InlineData("режим дублирование", "clone")]
    [InlineData("режим экранов только основной", "internal")]
    [InlineData("режим экранов только второй", "external")]
    public void Screen_modes(string phrase, string mode)
    {
        var intent = VoiceCommands.Parse(phrase);
        Assert.Equal(VoiceIntentKind.Topology, intent.Kind);
        Assert.Equal(mode, intent.Text);
    }

    [Theory]
    [InlineData("запри мышь", VoiceIntentKind.LockMouse)]
    [InlineData("отпусти мышь", VoiceIntentKind.UnlockMouse)]
    [InlineData("чёрный экран", VoiceIntentKind.BlackScreen)]
    [InlineData("верни экран", VoiceIntentKind.Release)]
    [InlineData("следующая страница", VoiceIntentKind.Page)]
    [InlineData("предыдущий профиль", VoiceIntentKind.Profile)]
    [InlineData("микс на зрителей", VoiceIntentKind.Mix)]
    [InlineData("курсор на следующий экран", VoiceIntentKind.NextDisplay)]
    [InlineData("что-то непонятное", VoiceIntentKind.None)]
    [InlineData("", VoiceIntentKind.None)]
    public void Other_commands(string phrase, VoiceIntentKind kind) => Assert.Equal(kind, VoiceCommands.Parse(phrase).Kind);

    [Fact]
    public void Page_and_profile_direction()
    {
        Assert.Equal(1, VoiceCommands.Parse("следующая страница").Value);
        Assert.Equal(-1, VoiceCommands.Parse("предыдущая страница").Value);
        Assert.Equal(1, VoiceCommands.Parse("следующий профиль").Value);
    }

    [Fact]
    public async Task Executor_sets_channel_volume_and_changes_it_relatively()
    {
        var (state, mixer, actions, _) = HardwareProtocolTests.CreateSetup();
        var voice = new VoiceExecutor(state, mixer, actions);

        var r = await voice.ExecuteAsync("громкость игры 30");
        Assert.True(r.Success);
        Assert.Equal(30, mixer.GetState().Channels.First(c => c.Id == "game").Creator);
        Assert.Contains("30", r.Reply);

        await voice.ExecuteAsync("чуть громче игру");
        Assert.Equal(33, mixer.GetState().Channels.First(c => c.Id == "game").Creator);

        await voice.ExecuteAsync("выключи звук игры");
        Assert.True(mixer.GetState().Channels.First(c => c.Id == "game").CreatorMuted);
        await voice.ExecuteAsync("включи звук игры");
        Assert.False(mixer.GetState().Channels.First(c => c.Id == "game").CreatorMuted);
    }

    [Fact]
    public async Task Executor_switches_pages_and_reports_unknown_phrases()
    {
        var (state, mixer, actions, _) = HardwareProtocolTests.CreateSetup();
        var voice = new VoiceExecutor(state, mixer, actions);

        var r = await voice.ExecuteAsync("следующая страница");
        Assert.True(r.Success);
        Assert.Equal("page2", state.ActivePage.Id);

        var bad = await voice.ExecuteAsync("спой песню");
        Assert.False(bad.Success);
    }

    [Theory]
    [InlineData("пауза", VoiceIntentKind.MediaPause)]
    [InlineData("поставь на паузу", VoiceIntentKind.MediaPause)]
    [InlineData("останови музыку", VoiceIntentKind.MediaPause)]
    [InlineData("приостанови воспроизведение", VoiceIntentKind.MediaPause)]
    [InlineData("продолжи", VoiceIntentKind.MediaPlay)]
    [InlineData("сними с паузы", VoiceIntentKind.MediaPlay)]
    [InlineData("возобнови музыку", VoiceIntentKind.MediaPlay)]
    [InlineData("следующий трек", VoiceIntentKind.MediaNext)]
    [InlineData("пропусти песню", VoiceIntentKind.MediaNext)]
    [InlineData("предыдущий трек", VoiceIntentKind.MediaPrev)]
    [InlineData("верни песню", VoiceIntentKind.MediaPrev)]
    public void Media_commands(string phrase, VoiceIntentKind kind) => Assert.Equal(kind, VoiceCommands.Parse(phrase).Kind);

    [Theory]
    [InlineData("включи музыку", VoiceIntentKind.Unmute)]             // остаётся включением звука музыки
    [InlineData("выключи звук", VoiceIntentKind.Mute)]
    [InlineData("следующая страница", VoiceIntentKind.Page)]
    [InlineData("следующий профиль", VoiceIntentKind.Profile)]
    public void Media_words_do_not_steal_other_commands(string phrase, VoiceIntentKind kind) => Assert.Equal(kind, VoiceCommands.Parse(phrase).Kind);

    [Theory]
    [InlineData("какая погода", VoiceIntentKind.Weather, null)]
    [InlineData("что на улице", VoiceIntentKind.Weather, null)]
    [InlineData("сколько градусов на улице", VoiceIntentKind.Weather, null)]
    [InlineData("какая температура процессора", VoiceIntentKind.Status, "cpu_temp")]
    [InlineData("температура видеокарты", VoiceIntentKind.Status, "gpu_temp")]
    [InlineData("насколько загружен процессор", VoiceIntentKind.Status, "cpu_load")]
    [InlineData("сколько свободно оперативной памяти", VoiceIntentKind.Status, "ram")]
    [InlineData("какая скорость интернета", VoiceIntentKind.Status, "net")]
    [InlineData("сколько места на диске", VoiceIntentKind.Status, "disk")]
    [InlineData("микрофон звонок", VoiceIntentKind.MicPreset, "call")]
    [InlineData("набор микрофона стрим", VoiceIntentKind.MicPreset, "stream")]
    [InlineData("включи обработку подкаст", VoiceIntentKind.MicPreset, "podcast")]
    [InlineData("переключи на сцену игра", VoiceIntentKind.ObsScene, "игра")]
    public void Assistant_questions_and_obs_commands(string phrase, VoiceIntentKind kind, string? text)
    {
        var intent = VoiceCommands.Parse(phrase);
        Assert.Equal(kind, intent.Kind);
        Assert.Equal(text, intent.Text);
    }

    [Theory]
    [InlineData("начни стрим", VoiceIntentKind.ObsStream, 1)]
    [InlineData("останови трансляцию", VoiceIntentKind.ObsStream, 0)]
    [InlineData("начни запись", VoiceIntentKind.ObsRecord, 1)]
    [InlineData("останови запись", VoiceIntentKind.ObsRecord, 0)]
    public void Obs_start_and_stop(string phrase, VoiceIntentKind kind, int value)
    {
        var intent = VoiceCommands.Parse(phrase);
        Assert.Equal(kind, intent.Kind);
        Assert.Equal(value, intent.Value);
    }

    [Theory]
    [InlineData(1, "градус")]
    [InlineData(2, "градуса")]
    [InlineData(5, "градусов")]
    [InlineData(11, "градусов")]
    [InlineData(21, "градус")]
    [InlineData(24, "градуса")]
    [InlineData(112, "градусов")]
    public void Russian_plural_forms(int n, string expected) => Assert.Equal(expected, VoiceExecutor.Plural(n, "градус", "градуса", "градусов"));

    [Fact]
    public void Temperatures_are_spoken_with_sign() => Assert.Equal("минус 5 плюс 7 0", VoiceExecutor.SignedDegrees(-5.2) + " " + VoiceExecutor.SignedDegrees(7.4) + " " + VoiceExecutor.SignedDegrees(0.2));

    [Theory]
    [InlineData("отключи уведомление")]
    [InlineData("сними уведомление с часов")]
    [InlineData("убери это уведомление")]
    [InlineData("я прочитал")]
    [InlineData("хватит напоминать")]
    public void Alert_acknowledge_phrases(string phrase) => Assert.Equal(VoiceIntentKind.AlertAck, VoiceCommands.Parse(phrase).Kind);

    [Theory]
    [InlineData("поставь будильник на семь тридцать", VoiceIntentKind.ScheduleAdd)]
    [InlineData("напомни через двадцать минут выпить воду", VoiceIntentKind.ScheduleAdd)]
    [InlineData("разбуди меня завтра в восемь", VoiceIntentKind.ScheduleAdd)]
    [InlineData("что запланировано", VoiceIntentKind.ScheduleList)]
    [InlineData("какие у меня будильники", VoiceIntentKind.ScheduleList)]
    [InlineData("отмени будильники", VoiceIntentKind.ScheduleClear)]
    [InlineData("отмени напоминания", VoiceIntentKind.ScheduleClear)]
    [InlineData("выключи будильник", VoiceIntentKind.AlarmStop)]
    [InlineData("стоп", VoiceIntentKind.AlarmStop)]
    [InlineData("отложи будильник", VoiceIntentKind.AlarmSnooze)]
    [InlineData("ещё пять минут", VoiceIntentKind.AlarmSnooze)]
    [InlineData("отключи уведомление", VoiceIntentKind.AlertAck)]
    [InlineData("убери напоминание с часов", VoiceIntentKind.AlertAck)]
    public void Scheduler_phrases(string phrase, VoiceIntentKind kind) => Assert.Equal(kind, VoiceCommands.Parse(phrase).Kind);

    [Fact]
    public async Task Scheduler_executor_creates_lists_snoozes_and_stops()
    {
        var now = new DateTime(2026, 10, 26, 6, 0, 0);
        var storage = new List<DeckPanel.Core.Schedule.ScheduleTask>();
        var schedule = new DeckPanel.Core.Schedule.ScheduleService(storage, () => { });
        var (state, mixer, actions, _) = HardwareProtocolTests.CreateSetup();
        var voice = new VoiceExecutor(state, mixer, actions, null, null, null, schedule, () => now);

        var added = await voice.ExecuteAsync("поставь будильник на семь тридцать");
        Assert.True(added.Success);
        Assert.Equal("Будильник сегодня в 07:30", added.Reply);
        Assert.Single(storage);
        Assert.Contains("07:30", (await voice.ExecuteAsync("что запланировано")).Reply);

        Assert.False((await voice.ExecuteAsync("выключи будильник")).Success);          // ничего не звонит
        schedule.StartAlarm(storage[0]);
        Assert.Equal("Отложил на девять минут", (await voice.ExecuteAsync("отложи будильник")).Reply);
        Assert.NotNull(storage[0].SnoozedUntil);
        schedule.StartAlarm(storage[0]);
        Assert.True((await voice.ExecuteAsync("выключи будильник")).Success);
        Assert.Equal("Будильники удалены", (await voice.ExecuteAsync("отмени будильники")).Reply);
        Assert.Empty(storage);
    }

    [Theory]
    [InlineData("яркость пятьдесят", VoiceIntentKind.Brightness, 50, "all")]
    [InlineData("яркость монитора 30", VoiceIntentKind.Brightness, 30, "all")]
    [InlineData("яркость основного монитора семьдесят", VoiceIntentKind.Brightness, 70, "primary")]
    [InlineData("яркость второго монитора 20", VoiceIntentKind.Brightness, 20, "secondary")]
    [InlineData("ярче", VoiceIntentKind.BrightnessStep, 10, "all")]
    [InlineData("чуть ярче", VoiceIntentKind.BrightnessStep, 5, "all")]
    [InlineData("темнее", VoiceIntentKind.BrightnessStep, -10, "all")]
    [InlineData("сделай темнее основной монитор на двадцать", VoiceIntentKind.BrightnessStep, -20, "primary")]
    [InlineData("убавь яркость", VoiceIntentKind.BrightnessStep, -10, "all")]
    [InlineData("контраст шестьдесят", VoiceIntentKind.Contrast, 60, "all")]
    public void Monitor_brightness_and_contrast(string phrase, VoiceIntentKind kind, int value, string target)
    {
        var intent = VoiceCommands.Parse(phrase);
        Assert.Equal(kind, intent.Kind);
        Assert.Equal(value, intent.Value);
        Assert.Equal(target, intent.Text);
    }

    [Theory]
    [InlineData("переключи вход на HDMI", "hdmi", 0)]
    [InlineData("переключи вход на эйчдиэмай два", "hdmi", 2)]
    [InlineData("вход дисплей порт", "displayport", 0)]
    [InlineData("смени вход на vga", "vga", 0)]
    public void Monitor_input_phrases(string phrase, string kind, int number)
    {
        var intent = VoiceCommands.Parse(phrase);
        Assert.Equal(VoiceIntentKind.MonitorInput, intent.Kind);
        Assert.Equal(kind, intent.Text);
        Assert.Equal(number, intent.Value);
    }

    [Theory]
    [InlineData("режим кино", "кино")]
    [InlineData("включи режим ночь", "ночь")]
    [InlineData("пресет день", "день")]
    public void Image_preset_phrases(string phrase, string name)
    {
        var intent = VoiceCommands.Parse(phrase);
        Assert.Equal(VoiceIntentKind.ImagePreset, intent.Kind);
        Assert.Equal(name, intent.Text);
    }

    [Theory]
    [InlineData("режим экранов расширение", VoiceIntentKind.Topology)]
    [InlineData("громкость игры тридцать", VoiceIntentKind.SetVolume)]
    [InlineData("убавь звук", VoiceIntentKind.Quieter)]
    [InlineData("тише", VoiceIntentKind.Quieter)]
    public void Monitor_words_do_not_steal_other_commands(string phrase, VoiceIntentKind kind) => Assert.Equal(kind, VoiceCommands.Parse(phrase).Kind);

    [Theory]
    [InlineData("покажи номера мониторов", VoiceIntentKind.IdentifyMonitors, 0)]
    [InlineData("какой это монитор", VoiceIntentKind.IdentifyMonitors, 0)]
    [InlineData("выровняй яркость", VoiceIntentKind.MatchBrightness, 0)]
    [InlineData("сделай основным второй монитор", VoiceIntentKind.PrimaryMonitor, 2)]
    [InlineData("смени основной монитор", VoiceIntentKind.PrimaryMonitor, 0)]
    [InlineData("выключи второй монитор", VoiceIntentKind.BlackScreen, 2)]
    [InlineData("чёрный экран", VoiceIntentKind.BlackScreen, 2)]
    [InlineData("погаси третий монитор", VoiceIntentKind.BlackScreen, 3)]
    [InlineData("выключи основной монитор", VoiceIntentKind.BlackScreen, 1)]
    public void Multi_monitor_phrases(string phrase, VoiceIntentKind kind, int value)
    {
        var intent = VoiceCommands.Parse(phrase);
        Assert.Equal(kind, intent.Kind);
        Assert.Equal(value, intent.Value);
    }
}
