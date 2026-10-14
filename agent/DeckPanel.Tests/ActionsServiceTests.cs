using DeckPanel.Core.Actions;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Config;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Models;
using DeckPanel.Core.State;

namespace DeckPanel.Tests;

public class ActionsServiceTests
{
    private sealed class FakeHandler : IActionHandler
    {
        public List<ActionDescriptor> DescriptorsList { get; } = new();
        public List<(string Type, IReadOnlyDictionary<string, string> Params)> Executions { get; } = new();
        public bool ReturnError { get; set; }

        public IReadOnlyList<ActionDescriptor> Descriptors => DescriptorsList;

        public Task<ActionResult> ExecuteAsync(string actionType, IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default)
        {
            Executions.Add((actionType, parameters));
            return Task.FromResult(ReturnError ? new ActionResult(false, "fake error") : new ActionResult(true));
        }

        public void Dispose() { }
    }

    private static (ActionsService, AgentState, MixerService) CreateService()
    {
        var cfg = new AgentConfig();
        var prof = new Profile
        {
            Id = "p1",
            Name = "Default",
            ActivePageId = "page1",
            Pages = new List<Page>
            {
                new Page
                {
                    Id = "page1",
                    Name = "Main",
                    Actions = new List<ActionSlot>
                    {
                        new ActionSlot { Index = 0, ActionType = "test.action", Name = "Test", Icon = "⚡" },
                        new ActionSlot { Index = 1, ActionType = "obs.record_toggle", Name = "Record", Icon = "⏺️" },
                    }
                }
            }
        };
        cfg.Profiles.Add(prof);
        cfg.ActiveProfileId = "p1";

        var store = new ConfigStore(Path.Combine(Path.GetTempPath(), $"deckpanel-test-{Guid.NewGuid():N}.json"));
        var state = new AgentState(store, cfg, "0.1.0");
        var mixer = new MixerService(cfg.Mixer, state.SyncRoot, state.Persist, () => new FakeAudioBackend());

        var actions = new ActionsService(state, mixer);
        return (actions, state, mixer);
    }

    private sealed class FakeAudioBackend : IAudioBackend
    {
        public string? DeviceName => "Speakers";
        public IReadOnlyList<AudioSession> GetSessions() => Array.Empty<AudioSession>();
        public void SetSession(string id, float? vol, bool? muted) { }
        public float GetPeak(string id) => 0f;
        public MicState? GetMic() => new(1f, false);
        public void SetMic(float? vol, bool? muted) { }
        public float GetMicPeak() => 0f;
        public IReadOnlyList<AudioDeviceDef> GetDevices() => Array.Empty<AudioDeviceDef>();
        public bool SetDefaultDevice(string deviceId) => true;
        public void SetDeviceVolume(string deviceId, float? vol, bool? muted) { }
        public void Dispose() { }
    }

    [Fact]
    public async Task GetAllDescriptors_and_ExecuteActionAsync_delegate_to_handler()
    {
        var (actions, _, _) = CreateService();
        var handler = new FakeHandler();
        handler.DescriptorsList.Add(new ActionDescriptor("test.action", "Test Action", "Category", "⚡", Array.Empty<ActionParamDef>()));

        actions.RegisterHandler(handler);

        var descriptors = actions.GetAllDescriptors();
        Assert.Single(descriptors);
        Assert.Equal("test.action", descriptors[0].Type);

        var res = await actions.ExecuteActionAsync("test.action", new Dictionary<string, string> { ["foo"] = "bar" });
        Assert.True(res.Success);
        Assert.Single(handler.Executions);
        Assert.Equal("test.action", handler.Executions[0].Type);
        Assert.Equal("bar", handler.Executions[0].Params["foo"]);
    }

    [Fact]
    public async Task ExecuteSlotAsync_executes_slot_from_active_page()
    {
        var (actions, _, _) = CreateService();
        var handler = new FakeHandler();
        handler.DescriptorsList.Add(new ActionDescriptor("test.action", "Test Action", "Category", "⚡", Array.Empty<ActionParamDef>()));
        actions.RegisterHandler(handler);

        var res = await actions.ExecuteSlotAsync(0);
        Assert.True(res.Success);
        Assert.Single(handler.Executions);
        Assert.Equal("test.action", handler.Executions[0].Type);

        var emptyRes = await actions.ExecuteSlotAsync(3); // пустой слот
        Assert.False(emptyRes.Success);
    }

    [Fact]
    public void SetActionSlot_modifies_and_persists_slot()
    {
        var (actions, state, _) = CreateService();

        var ok = actions.SetActionSlot("page1", 2, "new.action", "New Action", "🎯", new Dictionary<string, string> { ["k"] = "v" });
        Assert.True(ok);

        var page = state.Config.Profiles[0].Pages[0];
        var slot = page.Actions.FirstOrDefault(a => a.Index == 2);
        Assert.NotNull(slot);
        Assert.Equal("new.action", slot.ActionType);
        Assert.Equal("New Action", slot.Name);
        Assert.Equal("🎯", slot.Icon);
        Assert.Equal("v", slot.Params["k"]);
    }

    [Fact]
    public void GetState_reflects_live_media_and_obs_status()
    {
        var (actions, _, _) = CreateService();

        actions.UpdateMediaState(new MediaState(true, "Song Title", "Artist", "Album"));
        actions.UpdateObsState(new ObsState(true, false, true, "Game", new[] { "Game", "Chat" }));

        var state = actions.GetState();
        Assert.NotNull(state.Media);
        Assert.True(state.Media.IsPlaying);
        Assert.Equal("Song Title", state.Media.Title);

        Assert.NotNull(state.Obs);
        Assert.True(state.Obs.Recording);
        Assert.False(state.Obs.Streaming);

        // Слот 1 имеет тип obs.record_toggle, поэтому при Recording = true он должен быть active
        Assert.True(state.Slots.ContainsKey(1));
        Assert.True(state.Slots[1].Active);
        Assert.Equal("Запись", state.Slots[1].Subtitle);
    }

    [Fact]
    public void GetState_reflects_live_discord_voice_settings()
    {
        var (actions, state, _) = CreateService();

        // Назначаем слот 0 как discord.mute_toggle, слот 1 как discord.deafen_toggle
        actions.SetActionSlot("page1", 0, "discord.mute_toggle", "Mute", "🎙️", new Dictionary<string, string>());
        actions.SetActionSlot("page1", 1, "discord.deafen_toggle", "Deafen", "🎧", new Dictionary<string, string>());

        // 1. Дискорд выключен
        actions.UpdateDiscordState(new DiscordState(false, false, false));
        var s1 = actions.GetState();
        Assert.NotNull(s1.Discord);
        Assert.False(s1.Discord.Connected);
        Assert.False(s1.Slots[0].Active);
        Assert.Equal("Хоткей", s1.Slots[0].Subtitle);

        // 2. Дискорд подключен, Mute = true
        actions.UpdateDiscordState(new DiscordState(true, true, false, "Streamer"));
        var s2 = actions.GetState();
        Assert.True(s2.Discord!.Connected);
        Assert.True(s2.Discord.Muted);
        Assert.True(s2.Slots[0].Active);
        Assert.Equal("🔇", s2.Slots[0].Icon);
        Assert.Equal("Muted", s2.Slots[0].Subtitle);
        Assert.False(s2.Slots[1].Active);

        // 3. Deafen = true
        actions.UpdateDiscordState(new DiscordState(true, true, true, "Streamer"));
        var s3 = actions.GetState();
        Assert.True(s3.Slots[1].Active);
        Assert.Equal("🔕", s3.Slots[1].Icon);
        Assert.Equal("Заглушен", s3.Slots[1].Subtitle);
    }

    private sealed class TestMetricSource : IMetricsSource
    {
        public MetricsSample SampleData = new(1, new Dictionary<string, double?>
        {
            [MetricCatalog.CpuLoad] = 88.0,
            [MetricCatalog.CpuTemp] = 82.0,
            [MetricCatalog.GpuTemp] = 65.0,
            [MetricCatalog.RamUsed] = 12.0,
            [MetricCatalog.DiskActivity] = 45.0,
        }, new[] { 88.0 });

        public IReadOnlyList<string> Warnings => Array.Empty<string>();
        public HardwareInfo GetInfo() => new("Test CPU", 8, "Test GPU", 16, Array.Empty<DriveInfoDto>());
        public MetricsSample Sample() => SampleData;
        public void Dispose() { }
    }

    [Fact]
    public async Task GetState_reflects_live_metric_slot_values_and_alerts()
    {
        var cfg = new AgentConfig();
        var prof = new Profile
        {
            Id = "p1",
            Name = "Default",
            ActivePageId = "page1",
            Pages = new List<Page>
            {
                new Page
                {
                    Id = "page1",
                    Name = "Main",
                    Actions = new List<ActionSlot>
                    {
                        new ActionSlot { Index = 0, ActionType = "metric.cpu_load", Name = "CPU" },
                        new ActionSlot { Index = 1, ActionType = "metric.cpu_temp", Name = "CPU Temp" },
                        new ActionSlot { Index = 2, ActionType = "metric.gpu_temp", Name = "GPU Temp" },
                        new ActionSlot { Index = 3, ActionType = "metric.ram_free", Name = "RAM Free" },
                    }
                }
            }
        };
        cfg.Profiles.Add(prof);
        cfg.ActiveProfileId = "p1";

        var store = new ConfigStore(Path.Combine(Path.GetTempPath(), $"deckpanel-test-{Guid.NewGuid():N}.json"));
        var state = new AgentState(store, cfg, "0.1.0");
        var mixer = new MixerService(cfg.Mixer, state.SyncRoot, state.Persist, () => new FakeAudioBackend());
        var src = new TestMetricSource();
        using var metrics = new MetricsService(src) { Interval = TimeSpan.FromMilliseconds(20) };

        using var actions = new ActionsService(state, mixer, metrics);
        // Дождёмся первого замера метрик
        var s = await metrics.WaitForSampleAsync(TimeSpan.FromSeconds(2));
        Assert.NotNull(s);

        var st = actions.GetState();

        // Слот 0: CPU Load = 88% -> active = true (>= 85%), Subtitle = 88%
        Assert.True(st.Slots[0].Active);
        Assert.Equal("88%", st.Slots[0].Subtitle);

        // Слот 1: CPU Temp = 82°C -> active = true (>= 80%), Subtitle = 82°C
        Assert.True(st.Slots[1].Active);
        Assert.Equal("82°C", st.Slots[1].Subtitle);

        // Слот 2: GPU Temp = 65°C -> active = false (< 80%), Subtitle = 65°C
        Assert.False(st.Slots[2].Active);
        Assert.Equal("65°C", st.Slots[2].Subtitle);

        // Слот 3: RAM Free = 16 - 12 = 4.0 ГБ -> active = false, Subtitle = 4.0 ГБ своб.
        Assert.False(st.Slots[3].Active);
        Assert.Equal("4.0 ГБ своб.", st.Slots[3].Subtitle);
    }
}
