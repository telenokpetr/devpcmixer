using DeckPanel.Core.Assistant;

namespace DeckPanel.Tests;

public class AssistantLogTests
{
    [Fact]
    public void KeepsRecentEntriesAndRejectsBadInput()
    {
        var log = new AssistantLog();
        Assert.False(log.Add("heard", "  "));
        Assert.False(log.Add("hack", "текст"));
        for (var i = 0; i < 250; i++) Assert.True(log.Add(AssistantKinds.Heard, "фраза " + i));
        var state = log.GetState(500);
        Assert.Equal(200, state.Entries.Count);
        Assert.Equal("фраза 249", state.Entries[^1].Text);
        Assert.Equal(80, log.GetState().Entries.Count);
    }

    [Fact]
    public void OnlineAgeGrowsUntilNextBeat()
    {
        var now = DateTimeOffset.UnixEpoch;
        var log = new AssistantLog(() => now);
        Assert.False(log.GetState().EverSeen);
        log.Beat(new Dictionary<string, string> { ["brain"] = "ключ задан" });
        now += TimeSpan.FromSeconds(50);
        var state = log.GetState();
        Assert.True(state.EverSeen);
        Assert.Equal(50, state.AgeSeconds);
        Assert.Equal("ключ задан", state.Info["brain"]);
        log.Beat(null);
        Assert.Equal(0, log.GetState().AgeSeconds);
        Assert.Equal("ключ задан", log.GetState().Info["brain"]);          // пульс без описания не стирает его
    }

    [Fact]
    public void LongTextIsTrimmedAndChangeIsRaised()
    {
        var log = new AssistantLog();
        var raised = 0;
        log.Changed += _ => raised++;
        log.Add(AssistantKinds.Said, new string('я', 1000));
        log.Beat(null);
        Assert.Equal(2, raised);
        Assert.Equal(300, log.GetState().Entries[0].Text.Length);
    }
}
