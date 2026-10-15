using DeckPanel.Core.Audio;
using DeckPanel.Core.Models;

namespace DeckPanel.Tests;

/// <summary>Связка MixerService с выходом Audience: что уходит движку и как Creator mute не мешает зрителям.</summary>
public class MixerAudienceTests
{
    private sealed class Backend : IAudioBackend
    {
        public List<AudioSession> Sessions = new();

        public string? DeviceName => "Test speakers";
        public IReadOnlyList<AudioSession> GetSessions() => Sessions.ToList();

        public void SetSession(string id, float? volume, bool? muted)
        {
            var i = Sessions.FindIndex(s => s.Id == id);
            if (i >= 0) Sessions[i] = Sessions[i] with { Volume = volume ?? Sessions[i].Volume, Muted = muted ?? Sessions[i].Muted };
        }

        public float GetPeak(string id) => 0f;
        public MicState? GetMic() => new(0.8f, false);
        public void SetMic(float? volume, bool? muted) { }
        public float GetMicPeak() => 0f;
        public IReadOnlyList<AudioDeviceDef> GetDevices() => new[]
        {
            new AudioDeviceDef("dev-a", "Speakers", true, true),
            new AudioDeviceDef("dev-b", "Headphones", false, false),
        };
        public bool SetDefaultDevice(string deviceId) => true;
        public bool CanRouteApps => true;
        public readonly List<(int[] Pids, string? Device)> Routes = new();
        public bool SetAppOutput(IReadOnlyList<int> processIds, string? deviceId) { Routes.Add((processIds.ToArray(), deviceId)); return true; }
        public void SetDeviceVolume(string deviceId, float? volume, bool? muted) { }
        public void Dispose() { }
    }

    private sealed class FakeEngine : IAudienceEngine
    {
        public readonly List<AudienceFeed> Feeds = new();
        public AudienceStatus Status = new(true, true, "играет", 0);
        public Exception? ThrowOnUpdate;
        public bool Disposed;
        public event Action<AudienceStatus>? StatusChanged;

        public AudienceStatus Update(AudienceFeed feed)
        {
            if (ThrowOnUpdate is not null) throw ThrowOnUpdate;
            Feeds.Add(feed);
            return Status;
        }

        public void Raise(AudienceStatus status) => StatusChanged?.Invoke(status);
        public void Dispose() => Disposed = true;
    }

    private sealed class Rig : IDisposable
    {
        public readonly MixerConfig Cfg = new();
        public readonly Backend Backend = new();
        public readonly FakeEngine Engine = new();
        public readonly MixerService Mixer;
        public int FactoryCalls;
        public long Now = 10_000;

        public Rig(bool factoryThrows = false)
        {
            Mixer = new MixerService(Cfg, new object(), () => { }, () => Backend, () => Now, audienceFactory: () =>
            {
                FactoryCalls++;
                return factoryThrows ? throw new InvalidOperationException("нет движка") : Engine;
            });
            Mixer.Initialize();
        }

        public void Tick()
        {
            Now += 1100;
            Mixer.Step();
        }

        public AudienceFeed LastFeed => Engine.Feeds[^1];
        public AudioSession Session(string id) => Backend.Sessions.First(s => s.Id == id);
        public void Dispose() => Mixer.Dispose();
    }

    private static AudioSession App(string id, string process, float volume = 1f, bool muted = false, bool system = false, int pid = 0) =>
        new(id, pid > 0 ? pid : 100 + Math.Abs(id.GetHashCode() % 100), process, process, system, true, volume, muted);

    [Fact]
    public void Engine_is_not_created_while_audience_is_off()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("g1", "game"));
        rig.Tick();

        Assert.Equal(0, rig.FactoryCalls);
        Assert.False(rig.Mixer.GetState().Audience?.Enabled ?? false);
    }

    [Fact]
    public void Feed_lists_apps_but_not_system_sounds_the_agent_itself_or_pid_zero()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("g1", "game"));
        rig.Backend.Sessions.Add(App("sys", "SystemSounds", system: true));
        rig.Backend.Sessions.Add(App("self", "DeckPanel.Agent"));
        rig.Backend.Sessions.Add(App("zero", "ghost", pid: 0) with { ProcessId = 0 });
        rig.Mixer.SetAudienceDevice("cable");
        rig.Tick();

        Assert.Equal("cable", rig.LastFeed.DeviceId);
        var keys = rig.LastFeed.Sources.Select(s => s.Key).ToList();
        Assert.Contains("game", keys);
        Assert.DoesNotContain("deckpanel.agent", keys);
        Assert.DoesNotContain("systemsounds", keys);
        Assert.DoesNotContain("ghost", keys);
    }

    [Fact]
    public void Level_follows_the_audience_fader_and_compensation_follows_the_session_volume()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("g1", "game", volume: 0.5f));
        rig.Mixer.SetAudienceDevice("cable");
        rig.Mixer.SetVolume(Channels.Game, MixNames.Audience, 50);
        rig.Tick();

        var source = rig.LastFeed.Sources.Single(s => s.Key == "game");
        Assert.Equal(0.25f, source.Level, 3);                   // 50% по шкале амплитуды: 0,5 в квадрате
        Assert.Equal(1f / (0.5f * 0.5f), source.Compensation, 3); // сессия на 0,5 даёт амплитуду 0,25
    }

    [Fact]
    public void Chat_and_system_channels_are_silent_for_the_audience_by_default()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("d1", "discord"));
        rig.Mixer.SetAudienceDevice("cable");
        rig.Tick();

        Assert.Equal(0f, rig.LastFeed.Sources.Single(s => s.Key == "discord").Level);
    }

    [Fact]
    public void Mute_all_silences_the_audience_too()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("g1", "game"));
        rig.Mixer.SetAudienceDevice("cable");
        rig.Tick();
        Assert.True(rig.LastFeed.Sources.Single().Level > 0);

        rig.Mixer.SetMuteAll(true);
        rig.Tick();
        Assert.Equal(0f, rig.LastFeed.Sources.Single().Level);
    }

    [Fact]
    public void Creator_mute_with_audience_on_uses_a_near_zero_volume_instead_of_the_mute_flag()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("g1", "game"));
        rig.Mixer.SetAudienceDevice("cable");
        rig.Tick();

        rig.Mixer.SetMute(Channels.Game, MixNames.Creator, true);
        rig.Tick();

        Assert.False(rig.Session("g1").Muted);   // флаг mute заглушил бы и захват
        Assert.Equal(AudienceMath.CreatorSilentVolume, rig.Session("g1").Volume, 5);
        Assert.True(rig.LastFeed.Sources.Single().Compensation >= 900_000f); // зрители слышат компенсированный звук
    }

    [Fact]
    public void Creator_mute_with_audience_off_uses_the_ordinary_mute_flag()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("g1", "game"));
        rig.Tick();

        rig.Mixer.SetMute(Channels.Game, MixNames.Creator, true);
        rig.Tick();

        Assert.True(rig.Session("g1").Muted);
        Assert.Equal(1f, rig.Session("g1").Volume, 3);
    }

    [Fact]
    public void Turning_audience_on_after_creator_mute_swaps_the_flag_for_the_silent_volume_and_back()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("g1", "game"));
        rig.Tick();
        rig.Mixer.SetMute(Channels.Game, MixNames.Creator, true);
        rig.Tick();
        Assert.True(rig.Session("g1").Muted);

        rig.Mixer.SetAudienceDevice("cable");
        rig.Tick();
        Assert.False(rig.Session("g1").Muted);
        Assert.Equal(AudienceMath.CreatorSilentVolume, rig.Session("g1").Volume, 5);

        rig.Mixer.SetAudienceDevice(null);
        rig.Tick();
        Assert.True(rig.Session("g1").Muted);
        Assert.Equal(1f, rig.Session("g1").Volume, 3);
    }

    [Fact]
    public void Unmuting_creator_restores_the_channel_volume()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("g1", "game"));
        rig.Mixer.SetAudienceDevice("cable");
        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, 70);
        rig.Tick();
        rig.Mixer.SetMute(Channels.Game, MixNames.Creator, true);
        rig.Tick();

        rig.Mixer.SetMute(Channels.Game, MixNames.Creator, false);
        rig.Tick();

        Assert.False(rig.Session("g1").Muted);
        Assert.Equal(0.7f, rig.Session("g1").Volume, 3);
    }

    [Fact]
    public void Unchanged_feed_is_not_sent_to_the_engine_again()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("g1", "game"));
        rig.Mixer.SetAudienceDevice("cable");
        rig.Tick();
        var sent = rig.Engine.Feeds.Count;

        rig.Tick();
        rig.Tick();
        Assert.Equal(sent, rig.Engine.Feeds.Count);

        rig.Mixer.SetVolume(Channels.Game, MixNames.Audience, 30);
        rig.Tick();
        Assert.Equal(sent + 1, rig.Engine.Feeds.Count);
    }

    [Fact]
    public void Engine_status_reaches_the_panel_state_and_async_changes_are_forwarded()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("g1", "game"));
        rig.Mixer.SetAudienceDevice("cable");
        rig.Tick();
        Assert.Equal("играет", rig.Mixer.GetState().Audience?.Message);

        var changes = 0;
        rig.Mixer.StateChanged += _ => changes++;
        rig.Engine.Raise(new AudienceStatus(true, false, "устройство пропало", 0));

        Assert.Equal("устройство пропало", rig.Mixer.GetState().Audience?.Message);
        Assert.True(changes > 0);
    }

    [Fact]
    public void Engine_that_fails_to_start_becomes_a_status_message_not_a_crash()
    {
        using var rig = new Rig(factoryThrows: true);
        rig.Backend.Sessions.Add(App("g1", "game"));
        rig.Mixer.SetAudienceDevice("cable");
        rig.Tick();
        rig.Tick();

        Assert.Equal(1, rig.FactoryCalls); // повторно не пытаемся каждый проход
        Assert.Contains("нет движка", rig.Mixer.GetState().Audience?.Message);
    }

    [Fact]
    public void Engine_that_throws_on_update_becomes_a_status_message()
    {
        using var rig = new Rig();
        rig.Engine.ThrowOnUpdate = new InvalidOperationException("сбой");
        rig.Backend.Sessions.Add(App("g1", "game"));
        rig.Mixer.SetAudienceDevice("cable");
        rig.Tick();

        Assert.Contains("сбой", rig.Mixer.GetState().Audience?.Message);
    }

    [Fact]
    public void Turning_audience_off_sends_an_empty_feed_and_disposing_the_mixer_disposes_the_engine()
    {
        var rig = new Rig();
        rig.Backend.Sessions.Add(App("g1", "game"));
        rig.Mixer.SetAudienceDevice("cable");
        rig.Tick();

        rig.Mixer.SetAudienceDevice(null);
        rig.Tick();
        Assert.Null(rig.LastFeed.DeviceId);

        rig.Dispose();
        Assert.True(rig.Engine.Disposed);
    }

    // ------------------------------------------------------------ громкость и mute отдельных приложений

    [Fact]
    public void App_volume_changes_only_that_app_and_survives_channel_fader_moves()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("a", "alpha"));
        rig.Backend.Sessions.Add(App("b", "beta"));
        rig.Tick();

        Assert.True(rig.Mixer.SetApp("alpha", 30, null));
        rig.Tick();
        Assert.Equal(0.3f, rig.Session("a").Volume, 3);
        Assert.Equal(1f, rig.Session("b").Volume, 3);

        // фейдер канала двигают: приложение с собственной громкостью её сохраняет, остальные следуют каналу
        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, 80);
        rig.Tick();
        Assert.Equal(0.3f, rig.Session("a").Volume, 3);
        Assert.Equal(0.8f, rig.Session("b").Volume, 3);
        Assert.True(rig.Mixer.GetState().Apps.First(a => a.Process == "alpha").Custom);
        Assert.False(rig.Mixer.GetState().Apps.First(a => a.Process == "beta").Custom);
    }

    [Fact]
    public void App_mute_uses_the_flag_without_audience_and_restores_volume_on_unmute()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("a", "alpha", volume: 0.6f));
        rig.Tick();

        rig.Mixer.SetApp("alpha", null, true);
        rig.Tick();
        Assert.True(rig.Session("a").Muted);

        rig.Mixer.SetApp("alpha", null, false);
        rig.Tick();
        Assert.False(rig.Session("a").Muted);
        Assert.Equal(0.6f, rig.Session("a").Volume, 3);
    }

    [Fact]
    public void App_mute_with_audience_on_keeps_the_signal_for_the_stream()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("a", "alpha", volume: 0.6f));
        rig.Mixer.SetAudienceDevice("cable");
        rig.Tick();

        rig.Mixer.SetApp("alpha", null, true);
        rig.Tick();
        Assert.False(rig.Session("a").Muted);
        Assert.Equal(AudienceMath.CreatorSilentVolume, rig.Session("a").Volume, 5);

        rig.Mixer.SetApp("alpha", null, false);
        rig.Tick();
        Assert.Equal(0.6f, rig.Session("a").Volume, 3);
    }

    [Fact]
    public void Resetting_an_app_returns_it_to_the_channel()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("a", "alpha"));
        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, 70);
        rig.Tick();
        rig.Mixer.SetApp("alpha", 20, true);
        rig.Tick();
        Assert.True(rig.Session("a").Muted);

        rig.Mixer.SetApp("alpha", null, null, reset: true);
        rig.Tick();
        Assert.False(rig.Session("a").Muted);
        Assert.Equal(0.7f, rig.Session("a").Volume, 3);
        Assert.False(rig.Mixer.GetState().Apps.Single().Custom);
    }

    [Fact]
    public void Resetting_an_app_in_an_untouched_channel_gives_back_its_own_volume_and_sound()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("a", "alpha", volume: 0.45f));
        rig.Tick();
        rig.Mixer.SetApp("alpha", 10, true);
        rig.Tick();

        rig.Mixer.SetApp("alpha", null, null, reset: true);
        rig.Tick();
        Assert.False(rig.Session("a").Muted);
        Assert.Equal(0.1f, rig.Session("a").Volume, 3); // громкость, заданная пользователем, остаётся: канал её не задаёт
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(double.NaN)]
    public void App_volume_outside_the_range_is_rejected(double value)
    {
        using var rig = new Rig();
        Assert.False(rig.Mixer.SetApp("alpha", value, null));
        Assert.False(rig.Mixer.SetApp("  ", 50, null));
    }

    [Fact]
    public void App_settings_are_saved_in_the_config_by_normalized_process_name()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("a", "Alpha.exe"));
        rig.Tick();
        rig.Mixer.SetApp("Alpha.exe", 40, null);

        Assert.Equal(40, rig.Cfg.AppOverrides["alpha"].Volume);
    }

    // ------------------------------------------------------------ устройство вывода приложения

    [Fact]
    public void App_output_is_applied_to_every_process_of_the_app_once()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("a1", "alpha", pid: 11));
        rig.Backend.Sessions.Add(App("a2", "alpha", pid: 12));
        rig.Backend.Sessions.Add(App("b1", "beta", pid: 21));
        rig.Tick();

        Assert.True(rig.Mixer.SetAppOutput("alpha", "dev-b"));
        rig.Tick();
        rig.Tick();

        var route = Assert.Single(rig.Backend.Routes);
        Assert.Equal("dev-b", route.Device);
        Assert.Equal(new[] { 11, 12 }, route.Pids.OrderBy(x => x));
        Assert.Equal("dev-b", rig.Mixer.GetState().Apps.First(a => a.Process == "alpha").Output);
        Assert.Null(rig.Mixer.GetState().Apps.First(a => a.Process == "beta").Output);
        Assert.True(rig.Mixer.GetState().CanRouteApps);
    }

    [Fact]
    public void New_process_of_a_routed_app_gets_the_device_too()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("a1", "alpha", pid: 11));
        rig.Mixer.SetAppOutput("alpha", "dev-b");
        rig.Tick();
        rig.Backend.Routes.Clear();

        rig.Backend.Sessions.Add(App("a2", "alpha", pid: 12)); // браузер открыл ещё один процесс со звуком
        rig.Tick();

        var route = Assert.Single(rig.Backend.Routes);
        Assert.Equal(new[] { 12 }, route.Pids);
    }

    [Fact]
    public void Clearing_the_output_returns_the_default_device_and_forgets_the_setting()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("a1", "alpha", pid: 11));
        rig.Mixer.SetAppOutput("alpha", "dev-b");
        rig.Tick();
        rig.Backend.Routes.Clear();

        Assert.True(rig.Mixer.SetAppOutput("alpha", null));
        rig.Tick();

        var route = Assert.Single(rig.Backend.Routes);
        Assert.Null(route.Device);
        Assert.Empty(rig.Cfg.AppOutputs);
    }

    [Fact]
    public void Unknown_device_is_kept_in_config_but_not_applied_until_it_appears()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(App("a1", "alpha", pid: 11));
        rig.Mixer.SetAppOutput("alpha", "dev-gone");
        rig.Tick();
        Assert.Empty(rig.Backend.Routes);
        Assert.Equal("dev-gone", rig.Cfg.AppOutputs["alpha"]);
    }

    [Fact]
    public void Output_needs_a_process_name()
    {
        using var rig = new Rig();
        Assert.False(rig.Mixer.SetAppOutput(" ", "dev-b"));
    }
}
