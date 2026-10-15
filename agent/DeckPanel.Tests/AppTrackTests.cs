using DeckPanel.Core.Actions;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Config;
using DeckPanel.Core.Hardware;
using DeckPanel.Core.Models;
using DeckPanel.Core.State;

namespace DeckPanel.Tests;

/// <summary>Треки, привязанные к одному приложению (app:&lt;процесс&gt;): энкодер, кнопка, строка состояния консоли и уровень сигнала.</summary>
public class AppTrackTests
{
    private sealed class Backend : IAudioBackend
    {
        public List<AudioSession> Sessions = new();
        public Dictionary<string, float> Peaks = new();

        public string? DeviceName => "Test speakers";
        public IReadOnlyList<AudioSession> GetSessions() => Sessions.ToList();

        public void SetSession(string id, float? volume, bool? muted)
        {
            var i = Sessions.FindIndex(s => s.Id == id);
            if (i >= 0) Sessions[i] = Sessions[i] with { Volume = volume ?? Sessions[i].Volume, Muted = muted ?? Sessions[i].Muted };
        }

        public float GetPeak(string id) => Peaks.GetValueOrDefault(id);
        public MicState? GetMic() => new(0.8f, false);
        public void SetMic(float? volume, bool? muted) { }
        public float GetMicPeak() => 0f;
        public IReadOnlyList<AudioDeviceDef> GetDevices() => Array.Empty<AudioDeviceDef>();
        public bool SetDefaultDevice(string deviceId) => true;
        public void SetDeviceVolume(string deviceId, float? volume, bool? muted) { }
        public void Dispose() { }
    }

    private sealed class Rig : IDisposable
    {
        public readonly Backend Backend = new();
        public readonly AgentState State;
        public readonly MixerService Mixer;
        public readonly ActionsService Actions;
        public long Now = 10_000;

        public Rig(string trackChannel = "app:opera")
        {
            var cfg = new AgentConfig();
            cfg.Profiles.Add(new Profile
            {
                Id = "p1", Name = "P", ActivePageId = "pg",
                Pages = { new Page { Id = "pg", Name = "Page", Tracks = { new TrackSlot { Index = 0, Channel = trackChannel, Name = "Opera", Color = "#06b6d4" } } } },
            });
            cfg.ActiveProfileId = "p1";
            var store = new ConfigStore(Path.Combine(Path.GetTempPath(), $"deckpanel-apptrack-{Guid.NewGuid():N}.json"));
            State = new AgentState(store, cfg, "0.1.0");
            Mixer = new MixerService(cfg.Mixer, State.SyncRoot, State.Persist, () => Backend, () => Now);
            Mixer.Initialize();
            Actions = new ActionsService(State, Mixer);
            Backend.Sessions.Add(new AudioSession("o1", 4242, "opera", "Opera", false, true, 0.5f, false));
            Tick();
        }

        public void Tick()
        {
            Now += 1100;
            Mixer.Step();
        }

        public AppState Opera => Mixer.GetState().Apps.First(a => a.Process == "opera");
        public void Dispose() => Mixer.Dispose();
    }

    [Fact]
    public async Task Encoder_turn_changes_the_volume_of_that_app_only()
    {
        using var rig = new Rig();
        var reply = await HardwareProtocol.ExecuteCommandAsync(HardwareProtocol.ParseLine("ENC 0 +5"), rig.State, rig.Mixer, rig.Actions, volumeStep: 2.0);
        rig.Tick();

        Assert.Equal(60, rig.Opera.Volume);
        Assert.True(rig.Opera.Custom);
        Assert.StartsWith("TRACK 0 app:opera 60 0 ", reply);
    }

    [Fact]
    public async Task Encoder_volume_is_clamped_to_the_range()
    {
        using var rig = new Rig();
        await HardwareProtocol.ExecuteCommandAsync(HardwareProtocol.ParseLine("ENC 0 +100"), rig.State, rig.Mixer, rig.Actions, volumeStep: 2.0);
        rig.Tick();
        Assert.Equal(100, rig.Opera.Volume);

        await HardwareProtocol.ExecuteCommandAsync(HardwareProtocol.ParseLine("ENC 0 -100"), rig.State, rig.Mixer, rig.Actions, volumeStep: 2.0);
        rig.Tick();
        Assert.Equal(0, rig.Opera.Volume);
    }

    [Fact]
    public async Task Encoder_button_toggles_mute_of_that_app()
    {
        using var rig = new Rig();
        var reply = await HardwareProtocol.ExecuteCommandAsync(HardwareProtocol.ParseLine("ENC_BTN 0"), rig.State, rig.Mixer, rig.Actions, volumeStep: 2.0);
        rig.Tick();
        Assert.True(rig.Opera.Muted);
        Assert.StartsWith("TRACK 0 app:opera 50 1 ", reply);

        await HardwareProtocol.ExecuteCommandAsync(HardwareProtocol.ParseLine("ENC_BTN 0"), rig.State, rig.Mixer, rig.Actions, volumeStep: 2.0);
        rig.Tick();
        Assert.False(rig.Opera.Muted);
    }

    [Fact]
    public async Task Encoder_does_nothing_when_the_app_is_not_running()
    {
        using var rig = new Rig("app:telegram");
        var reply = await HardwareProtocol.ExecuteCommandAsync(HardwareProtocol.ParseLine("ENC 0 +5"), rig.State, rig.Mixer, rig.Actions, volumeStep: 2.0);
        Assert.Null(reply);
        Assert.False(rig.Opera.Custom);
    }

    [Fact]
    public void Console_state_line_shows_the_app_volume_and_mute()
    {
        using var rig = new Rig();
        var track = rig.State.ActivePage.Tracks.Single();
        Assert.Equal("TRACK 0 app:opera 50 0 Opera #06b6d4", HardwareProtocol.FormatTrackState(0, track, rig.Mixer.GetState()));

        // приложения нет: показываем ноль без ошибок
        rig.Backend.Sessions.Clear();
        rig.Tick();
        Assert.Equal("TRACK 0 app:opera 0 0 Opera #06b6d4", HardwareProtocol.FormatTrackState(0, track, rig.Mixer.GetState()));
    }

    [Fact]
    public void Signal_level_is_published_per_app()
    {
        using var rig = new Rig();
        rig.Backend.Peaks["o1"] = 0.5f;
        VuSample? seen = null;
        rig.Mixer.VuSampled += s => seen = s;
        rig.Mixer.SubscribeVu();
        rig.Tick();

        Assert.NotNull(seen);
        Assert.True(seen!.Levels["app:opera"] > 0);
        Assert.Equal(seen.Levels["app:opera"], seen.Levels[Channels.Game]); // единственное приложение канала Game
    }
}
