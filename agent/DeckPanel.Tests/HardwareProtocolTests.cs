using DeckPanel.Core.Actions;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Config;
using DeckPanel.Core.Hardware;
using DeckPanel.Core.Models;
using DeckPanel.Core.State;

namespace DeckPanel.Tests;

public class HardwareProtocolTests
{
    internal sealed class FakeHandler : IActionHandler
    {
        public List<(string Type, IReadOnlyDictionary<string, string> Params)> Executions { get; } = new();
        public IReadOnlyList<ActionDescriptor> Descriptors { get; } = new[]
        {
            new ActionDescriptor("test.action", "Test", "Cat", "⚡", Array.Empty<ActionParamDef>()),
        };

        public Task<ActionResult> ExecuteAsync(string actionType, IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default)
        {
            Executions.Add((actionType, parameters));
            return Task.FromResult(new ActionResult(true));
        }

        public void Dispose() { }
    }

    private sealed class FakeAudioBackend : IAudioBackend
    {
        public string? DeviceName => "Test speakers";
        public IReadOnlyList<AudioSession> GetSessions() => Array.Empty<AudioSession>();
        public void SetSession(string sessionId, float? volume, bool? muted) { }
        public float GetPeak(string sessionId) => 0f;
        public MicState? GetMic() => new MicState(0.8f, false);
        public void SetMic(float? volume, bool? muted) { }
        public float GetMicPeak() => 0f;
        public IReadOnlyList<AudioDeviceDef> GetDevices() => Array.Empty<AudioDeviceDef>();
        public bool SetDefaultDevice(string deviceId) => false;
        public void SetDeviceVolume(string deviceId, float? volume, bool? muted) { }
        public void Dispose() { }
    }

    internal static (AgentState, MixerService, ActionsService, FakeHandler) CreateSetup()
    {
        var cfg = new AgentConfig();
        var prof = new Profile
        {
            Id = "p1",
            Name = "MainProfile",
            ActivePageId = "page1",
            Pages = new List<Page>
            {
                new Page
                {
                    Id = "page1",
                    Name = "Page 1",
                    Tracks = new List<TrackSlot>
                    {
                        new TrackSlot { Index = 0, Channel = "game", Name = "Game", Color = "#ffc83d" },
                        new TrackSlot { Index = 1, Channel = "chat", Name = "Chat", Color = "#3b82f6" },
                        new TrackSlot { Index = 2, Channel = "metric:gpu.temp", Name = "GPU", Color = "#ef4444" },
                    },
                    Actions = new List<ActionSlot>
                    {
                        new ActionSlot { Index = 0, ActionType = "test.action", Name = "Test Button" },
                    }
                },
                new Page
                {
                    Id = "page2",
                    Name = "Page 2",
                    Tracks = new List<TrackSlot>(),
                    Actions = new List<ActionSlot>()
                }
            }
        };
        cfg.Profiles.Add(prof);
        cfg.ActiveProfileId = "p1";
        cfg.Mixer.Channels["game"] = new ChannelLevel { Creator = 50, Engaged = true };
        cfg.Mixer.Channels["chat"] = new ChannelLevel { Creator = 70, CreatorMuted = false, Engaged = true };

        var store = new ConfigStore(Path.Combine(Path.GetTempPath(), $"deckpanel-hwtest-{Guid.NewGuid():N}.json"));
        var state = new AgentState(store, cfg, "0.1.0");
        var mixer = new MixerService(cfg.Mixer, state.SyncRoot, state.Persist, () => new FakeAudioBackend());
        var actions = new ActionsService(state, mixer);
        var handler = new FakeHandler();
        actions.RegisterHandler(handler);

        return (state, mixer, actions, handler);
    }

    [Theory]
    [InlineData("PING", HardwareCommandType.Ping, -1, 0)]
    [InlineData("HELLO", HardwareCommandType.Hello, -1, 0)]
    [InlineData("PAGE_NEXT", HardwareCommandType.PageNext, -1, 0)]
    [InlineData("PAGE_PREV", HardwareCommandType.PagePrev, -1, 0)]
    [InlineData("PROFILE_NEXT", HardwareCommandType.ProfileNext, -1, 0)]
    [InlineData("PROFILE_PREV", HardwareCommandType.ProfilePrev, -1, 0)]
    [InlineData("ENC 0 +2", HardwareCommandType.EncoderDelta, 0, 2)]
    [InlineData("ENC 1 -3", HardwareCommandType.EncoderDelta, 1, -3)]
    [InlineData("ENC_BTN 0", HardwareCommandType.EncoderButton, 0, 0)]
    [InlineData("BTN 2", HardwareCommandType.ActionButton, 2, 0)]
    public void ParseLine_ParsesCommandsCorrectly(string line, HardwareCommandType expectedType, int expectedIdx, int expectedDelta)
    {
        var cmd = HardwareProtocol.ParseLine(line);
        Assert.Equal(expectedType, cmd.Type);
        Assert.Equal(expectedIdx, cmd.Index);
        Assert.Equal(expectedDelta, cmd.Delta);
    }

    [Fact]
    public void ParseLine_ParsesJsonPayload()
    {
        var json = "{\"type\":\"set_volume\",\"channel\":\"game\",\"mix\":\"creator\",\"value\":80}";
        var cmd = HardwareProtocol.ParseLine(json);
        Assert.Equal(HardwareCommandType.Json, cmd.Type);
        Assert.NotNull(cmd.JsonDoc);
        Assert.Equal("set_volume", cmd.JsonDoc!.RootElement.GetProperty("type").GetString());
    }

    [Fact]
    public async Task ExecuteCommandAsync_EncoderDelta_AdjustsVolumeWithClamping()
    {
        var (state, mixer, actions, _) = CreateSetup();

        // 1. Поворот энкодера 0 на +5 (шаг 2.0) -> громкость должна стать 50 + 10 = 60
        var cmd = HardwareProtocol.ParseLine("ENC 0 +5");
        var reply = await HardwareProtocol.ExecuteCommandAsync(cmd, state, mixer, actions, volumeStep: 2.0);

        var st = mixer.GetState();
        var chan = st.Channels.First(c => c.Id == "game");
        Assert.Equal(60, chan.Creator);
        Assert.NotNull(reply);
        Assert.StartsWith("TRACK 0 game 60 0", reply);

        // 2. Поворот энкодера на +50 -> должно ограничиться 100
        var cmdMax = HardwareProtocol.ParseLine("ENC 0 +50");
        await HardwareProtocol.ExecuteCommandAsync(cmdMax, state, mixer, actions, volumeStep: 2.0);
        st = mixer.GetState();
        chan = st.Channels.First(c => c.Id == "game");
        Assert.Equal(100, chan.Creator);
    }

    [Fact]
    public async Task ExecuteCommandAsync_EncoderButton_TogglesMute()
    {
        var (state, mixer, actions, _) = CreateSetup();

        // 1. Нажатие на энкодер 1 (чат) -> Mute = true
        var cmd = HardwareProtocol.ParseLine("ENC_BTN 1");
        var reply = await HardwareProtocol.ExecuteCommandAsync(cmd, state, mixer, actions);

        var st = mixer.GetState();
        var chan = st.Channels.First(c => c.Id == "chat");
        Assert.True(chan.CreatorMuted);
        Assert.NotNull(reply);
        Assert.StartsWith("TRACK 1 chat 70 1", reply);

        // 2. Повторное нажатие -> Mute = false
        await HardwareProtocol.ExecuteCommandAsync(cmd, state, mixer, actions);
        st = mixer.GetState();
        chan = st.Channels.First(c => c.Id == "chat");
        Assert.False(chan.CreatorMuted);
    }

    [Fact]
    public async Task ExecuteCommandAsync_ActionButton_ExecutesSlotAction()
    {
        var (state, mixer, actions, handler) = CreateSetup();

        var cmd = HardwareProtocol.ParseLine("BTN 0");
        var reply = await HardwareProtocol.ExecuteCommandAsync(cmd, state, mixer, actions);

        Assert.Equal("ACT_OK 0", reply);
        Assert.Single(handler.Executions);
        Assert.Equal("test.action", handler.Executions[0].Type);
    }

    [Fact]
    public async Task ExecuteCommandAsync_PageNext_CyclesPages()
    {
        var (state, mixer, actions, _) = CreateSetup();
        Assert.Equal("page1", state.ActivePage.Id);

        var cmd = HardwareProtocol.ParseLine("PAGE_NEXT");
        var reply = await HardwareProtocol.ExecuteCommandAsync(cmd, state, mixer, actions);

        Assert.Equal("page2", state.ActivePage.Id);
        Assert.Equal("PAGE 1 Page 2", reply);
    }

    [Fact]
    public async Task ExecuteCommandAsync_ProfileNextAndPrev_CycleProfiles()
    {
        var (state, mixer, actions, _) = CreateSetup();
        var first = state.ActiveProfile.Id;
        Assert.Null(await HardwareProtocol.ExecuteCommandAsync(HardwareProtocol.ParseLine("PROFILE_NEXT"), state, mixer, actions)); // профиль один: нечего листать

        var second = state.CreateProfile("Второй")!;
        state.SetProfile(first);                                        // создание профиля могло переключить на него
        var reply = await HardwareProtocol.ExecuteCommandAsync(HardwareProtocol.ParseLine("PROFILE_NEXT"), state, mixer, actions);
        Assert.Equal(second.Id, state.ActiveProfile.Id);
        Assert.Equal("PROFILE 1 Второй", reply);

        await HardwareProtocol.ExecuteCommandAsync(HardwareProtocol.ParseLine("PROFILE_NEXT"), state, mixer, actions);
        Assert.Equal(first, state.ActiveProfile.Id);                    // по кругу

        await HardwareProtocol.ExecuteCommandAsync(HardwareProtocol.ParseLine("PROFILE_PREV"), state, mixer, actions);
        Assert.Equal(second.Id, state.ActiveProfile.Id);
    }

    [Fact]
    public void FormatMethods_GenerateValidSerialMessages()
    {
        var (state, mixer, _, _) = CreateSetup();
        var mState = mixer.GetState();
        var page = state.ActivePage;

        var t0 = HardwareProtocol.FormatTrackState(0, page.Tracks[0], mState);
        Assert.Equal("TRACK 0 game 50 0 Game #ffc83d", t0);

        var vuLevels = new Dictionary<string, int> { ["game"] = 64, ["chat"] = 28 };
        var vu = HardwareProtocol.FormatVuLevels(page, vuLevels);
        Assert.Equal("VU 64,28,0,0", vu);
    }
}
