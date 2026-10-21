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
}
