using System.Text.Json;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Models;
using DeckPanel.Core.Protocol;

namespace DeckPanel.Tests;

public class MixerServiceTests
{
    private sealed class FakeBackend : IAudioBackend
    {
        public List<AudioSession> Sessions = new();
        public MicState? Mic = new(0.8f, false);
        public Dictionary<string, float> Peaks = new();
        public float MicPeak;
        public float? OutputPeak;
        public float? GetOutputPeak() => OutputPeak;
        public readonly List<(string Id, float? Volume, bool? Muted)> Calls = new();
        public readonly List<(float? Volume, bool? Muted)> MicCalls = new();
        public bool Disposed;

        public string? DeviceName => "Test speakers";

        public int SessionReads;
        public IReadOnlyList<AudioSession> GetSessions() { SessionReads++; return Sessions.ToList(); }
        public OutputVolumeState? GetOutputVolume(string? deviceId = null)
        {
            var device = Devices.FirstOrDefault(d => deviceId is null ? d.IsDefault : d.Id == deviceId);
            return device is null ? null : new OutputVolumeState(device.Id, device.Volume, device.Muted, device.VolumeAvailable, device.VolumeSource);
        }

        public void SetSession(string sessionId, float? volume, bool? muted)
        {
            Calls.Add((sessionId, volume, muted));
            var i = Sessions.FindIndex(s => s.Id == sessionId);
            if (i < 0) return;
            Sessions[i] = Sessions[i] with { Volume = volume ?? Sessions[i].Volume, Muted = muted ?? Sessions[i].Muted };
        }

        public float GetPeak(string sessionId) => Peaks.GetValueOrDefault(sessionId);

        public MicState? GetMic() => Mic;

        public void SetMic(float? volume, bool? muted)
        {
            MicCalls.Add((volume, muted));
            if (Mic is { } m) Mic = new MicState(volume ?? m.Volume, muted ?? m.Muted);
        }

        public float GetMicPeak() => MicPeak;

        public List<AudioDeviceDef> Devices = new()
        {
            new AudioDeviceDef("dev-1", "Test speakers", true, true, "render", 1.0f, false),
            new AudioDeviceDef("dev-2", "Test headphones", false, false, "render", 0.7f, false),
            new AudioDeviceDef("dev-vbcable", "VB-Audio Cable", false, false, "render", 1.0f, false),
        };
        public readonly List<(string DeviceId, float? Volume, bool? Muted)> DeviceCalls = new();

        public IReadOnlyList<AudioDeviceDef> GetDevices() => Devices.ToList();

        public bool SetDefaultDevice(string deviceId)
        {
            var found = Devices.Any(d => d.Id == deviceId);
            if (!found) return false;
            for (int i = 0; i < Devices.Count; i++)
                Devices[i] = Devices[i] with { IsDefault = Devices[i].Id == deviceId };
            return true;
        }

        public void SetDeviceVolume(string deviceId, float? volume, bool? muted)
        {
            DeviceCalls.Add((deviceId, volume, muted));
            var i = Devices.FindIndex(d => d.Id == deviceId);
            if (i < 0) return;
            Devices[i] = Devices[i] with { Volume = volume ?? Devices[i].Volume, Muted = muted ?? Devices[i].Muted };
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class Rig : IDisposable
    {
        public readonly MixerConfig Cfg = new();
        public readonly FakeBackend Backend = new();
        public readonly MixerService Mixer;
        public long Now = 10_000;
        public int Persisted;

        public Rig()
        {
            Mixer = new MixerService(Cfg, new object(), () => Persisted++, () => Backend, () => Now);
            Mixer.Initialize();
        }

        /// <summary>Сдвигает время на секунду и делает проход: гарантированно перечитывает сессии.</summary>
        public void Tick()
        {
            Now += 1100;
            Mixer.Step();
        }

        public ChannelState Channel(string id) => Mixer.GetState().Channels.First(c => c.Id == id);
        public AppState App(string process) => Mixer.GetState().Apps.First(a => a.Process == process);

        public void Dispose() => Mixer.Dispose();
    }

    private static AudioSession Session(string id, string process, float volume = 1f, bool muted = false, bool system = false) =>
        new(id, 100 + id.GetHashCode() % 100, process, process, system, true, volume, muted);

    // ------------------------------------------------------------ уровни и безопасность

    [Fact]
    public void Untouched_channel_shows_real_volume_and_does_not_change_apps()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game", 0.4f));
        rig.Tick();

        Assert.Equal(40, rig.Channel(Channels.Game).Creator);
        Assert.False(rig.Channel(Channels.Game).Engaged);
        Assert.Empty(rig.Backend.Calls);
    }

    [Fact]
    public void The_agents_own_audio_sessions_are_never_controlled_by_faders()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("own", "deckpanel.agent", 0.9f));      // вывод Audience, обработка микрофона, микрофон консоли
        rig.Backend.Sessions.Add(Session("g1", "game", 0.4f));
        rig.Tick();

        rig.Mixer.SetVolume(Channels.System, MixNames.Creator, 0);
        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, 30);
        rig.Mixer.Step();

        Assert.DoesNotContain(rig.Backend.Calls, c => c.Id == "own");
        Assert.Equal(0.9f, rig.Backend.Sessions.First(x => x.Id == "own").Volume, 3);
    }

    [Fact]
    public void Moving_a_fader_engages_the_channel_and_sets_every_app_in_it()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("d1", "discord", 0.4f));
        rig.Backend.Sessions.Add(Session("t1", "telegram", 0.9f));
        rig.Backend.Sessions.Add(Session("s1", "spotify", 0.7f));
        rig.Tick();

        rig.Mixer.SetVolume(Channels.Chat, MixNames.Creator, 55);
        rig.Mixer.Step();

        Assert.Equal(0.55f, rig.Backend.Sessions.First(s => s.Id == "d1").Volume, 3);
        Assert.Equal(0.55f, rig.Backend.Sessions.First(s => s.Id == "t1").Volume, 3);
        Assert.Equal(0.7f, rig.Backend.Sessions.First(s => s.Id == "s1").Volume, 3); // другой канал не тронут
        Assert.True(rig.Channel(Channels.Chat).Engaged);
        Assert.Equal(55, rig.Channel(Channels.Chat).Creator);
    }

    [Fact]
    public void New_app_in_engaged_channel_gets_the_channel_volume()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("d1", "discord", 0.4f));
        rig.Tick();
        rig.Mixer.SetVolume(Channels.Chat, MixNames.Creator, 30);
        rig.Mixer.Step();

        rig.Backend.Sessions.Add(Session("t1", "telegram", 1f));
        rig.Tick();

        Assert.Equal(0.3f, rig.Backend.Sessions.First(s => s.Id == "t1").Volume, 3);
    }

    [Fact]
    public void Mute_on_untouched_channel_keeps_its_volume()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("m1", "spotify", 0.4f));
        rig.Tick();

        rig.Mixer.SetMute(Channels.Music, MixNames.Creator, true);
        rig.Mixer.Step();

        var s = rig.Backend.Sessions[0];
        Assert.True(s.Muted);
        Assert.Equal(0.4f, s.Volume, 3);
        Assert.Equal(40, rig.Channel(Channels.Music).Creator);
        Assert.True(rig.Channel(Channels.Music).CreatorMuted);
    }

    [Fact]
    public void Volume_is_clamped_and_invalid_input_is_ignored()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game", 0.5f));
        rig.Tick();

        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, 250);
        rig.Mixer.Step();
        Assert.Equal(100, rig.Channel(Channels.Game).Creator);

        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, -5);
        rig.Mixer.Step();
        Assert.Equal(0, rig.Channel(Channels.Game).Creator);

        var calls = rig.Backend.Calls.Count;
        rig.Mixer.SetVolume("nope", MixNames.Creator, 10);
        rig.Mixer.SetVolume(Channels.Game, "bogus", 10);
        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, double.NaN);
        rig.Mixer.SetMute("nope", MixNames.Creator, true);
        rig.Mixer.Step();
        Assert.Equal(calls, rig.Backend.Calls.Count);
    }

    // ------------------------------------------------------------ миксы и link

    [Fact]
    public void Audience_changes_are_stored_but_do_not_touch_audio()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game", 0.5f));
        rig.Tick();

        rig.Mixer.SetVolume(Channels.Game, MixNames.Audience, 20);
        rig.Mixer.Step();

        Assert.Equal(20, rig.Channel(Channels.Game).Audience);
        Assert.Equal(50, rig.Channel(Channels.Game).Creator);
        Assert.Empty(rig.Backend.Calls);
        Assert.False(rig.Channel(Channels.Game).Engaged);
    }

    [Fact]
    public void Link_moves_the_other_mix_by_the_same_difference()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game", 0.8f));
        rig.Tick();
        rig.Mixer.SetVolume(Channels.Game, MixNames.Audience, 60); // разница: Creator 80, Audience 60
        rig.Mixer.SetLink(true);

        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, 50); // Creator -30
        rig.Mixer.Step();

        Assert.Equal(50, rig.Channel(Channels.Game).Creator);
        Assert.Equal(30, rig.Channel(Channels.Game).Audience);
    }

    [Fact]
    public void Link_clamps_the_other_mix()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game", 0.5f));
        rig.Tick();
        rig.Mixer.SetVolume(Channels.Game, MixNames.Audience, 10);
        rig.Mixer.SetLink(true);

        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, 0); // -50, Audience уходит ниже нуля

        Assert.Equal(0, rig.Channel(Channels.Game).Audience);
    }

    [Fact]
    public void Link_mutes_both_mixes_together()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game"));
        rig.Tick();
        rig.Mixer.SetLink(true);

        rig.Mixer.SetMute(Channels.Game, MixNames.Creator, true);

        Assert.True(rig.Channel(Channels.Game).CreatorMuted);
        Assert.True(rig.Channel(Channels.Game).AudienceMuted);
    }

    [Fact]
    public void Without_link_audience_mute_does_not_mute_creator()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game"));
        rig.Tick();

        rig.Mixer.SetMute(Channels.Game, MixNames.Audience, true);
        rig.Mixer.Step();

        Assert.True(rig.Channel(Channels.Game).AudienceMuted);
        Assert.False(rig.Channel(Channels.Game).CreatorMuted);
        Assert.False(rig.Backend.Sessions[0].Muted);
    }

    // ------------------------------------------------------------ Mute all

    [Fact]
    public void Mute_all_mutes_everything_and_restores_previous_states()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game"));
        rig.Backend.Sessions.Add(Session("m1", "spotify", muted: true)); // уже был заглушён пользователем
        rig.Tick();

        rig.Mixer.SetMuteAll(true);
        rig.Mixer.Step();
        Assert.All(rig.Backend.Sessions, s => Assert.True(s.Muted));
        Assert.True(rig.Mixer.GetState().MuteAll);

        rig.Mixer.SetMuteAll(false);
        rig.Mixer.Step();
        Assert.False(rig.Backend.Sessions.First(s => s.Id == "g1").Muted);
        Assert.True(rig.Backend.Sessions.First(s => s.Id == "m1").Muted); // осталось как было
    }

    [Fact]
    public void Mute_all_also_covers_apps_that_start_later()
    {
        using var rig = new Rig();
        rig.Mixer.SetMuteAll(true);
        rig.Tick();

        rig.Backend.Sessions.Add(Session("n1", "newgame"));
        rig.Tick();

        Assert.True(rig.Backend.Sessions[0].Muted);
    }

    [Fact]
    public void Mute_all_mutes_the_microphone_even_if_never_touched_and_restores_it()
    {
        using var rig = new Rig();
        rig.Tick();

        rig.Mixer.SetMuteAll(true);
        rig.Mixer.Step();
        Assert.True(rig.Backend.Mic!.Muted);

        rig.Mixer.SetMuteAll(false);
        rig.Mixer.Step();
        Assert.False(rig.Backend.Mic!.Muted);
    }

    [Fact]
    public void Mute_all_left_over_from_a_previous_run_is_released_and_sound_returns()
    {
        var cfg = new MixerConfig { MuteAll = true };             // агент перезапустился, пока звук был выключен
        var backend = new FakeBackend();
        backend.Sessions.Add(Session("g1", "game", muted: true));
        backend.Sessions.Add(Session("d1", "Discord", muted: true));
        using var mixer = new MixerService(cfg, new object(), () => { }, () => backend, () => 10_000);
        mixer.Initialize();
        mixer.Step();

        Assert.False(mixer.GetState().MuteAll);
        Assert.All(backend.Sessions, s => Assert.False(s.Muted));
    }

    [Fact]
    public void Unmuting_one_app_while_mute_all_is_on_releases_it_and_restores_the_rest()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game"));
        rig.Backend.Sessions.Add(Session("m1", "spotify", muted: true));      // был заглушён до «Mute all»
        rig.Tick();
        rig.Mixer.SetMuteAll(true);
        rig.Mixer.Step();
        var sources = new List<string>();
        rig.Mixer.MuteAllChanged += (_, source) => sources.Add(source);

        rig.Mixer.SetApp("game", null, false);
        rig.Mixer.Step();

        Assert.False(rig.Mixer.GetState().MuteAll);
        Assert.False(rig.Backend.Sessions.First(s => s.Id == "g1").Muted);
        Assert.True(rig.Backend.Sessions.First(s => s.Id == "m1").Muted);     // остальные вернулись к прежнему состоянию
        Assert.Single(sources);
    }

    [Fact]
    public void Unmuting_a_channel_while_mute_all_is_on_releases_it()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game"));
        rig.Tick();
        rig.Mixer.SetMuteAll(true);
        rig.Mixer.Step();
        Assert.True(rig.Backend.Sessions[0].Muted);

        rig.Mixer.SetMute(Channels.Game, MixNames.Creator, false);
        rig.Mixer.Step();

        Assert.False(rig.Mixer.GetState().MuteAll);
        Assert.False(rig.Backend.Sessions[0].Muted);
    }

    [Fact]
    public void Mute_all_reports_who_changed_it()
    {
        using var rig = new Rig();
        var seen = new List<(bool Muted, string Source)>();
        rig.Mixer.MuteAllChanged += (muted, source) => seen.Add((muted, source));
        rig.Mixer.SetMuteAll(true);
        rig.Mixer.SetMuteAll(false);
        Assert.Equal(new[] { (true, "MixerServiceTests"), (false, "MixerServiceTests") }, seen);
    }

    // ------------------------------------------------------------ привязка приложений

    [Fact]
    public void Default_rules_route_known_apps_and_fall_back_to_game()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("d", "Discord"));
        rig.Backend.Sessions.Add(Session("s", "Spotify"));
        rig.Backend.Sessions.Add(Session("x", "somegame"));
        rig.Backend.Sessions.Add(Session("sys", "SystemSounds", system: true));
        rig.Tick();

        Assert.Equal(Channels.Chat, rig.App("Discord").Channel);
        Assert.Equal(Channels.Music, rig.App("Spotify").Channel);
        Assert.Equal(Channels.Game, rig.App("somegame").Channel);
        Assert.Equal(Channels.System, rig.App("SystemSounds").Channel);
    }

    [Fact]
    public void Assigning_an_app_moves_it_and_applies_the_new_channel_level()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("c1", "chrome", 1f));
        rig.Tick();
        rig.Mixer.SetVolume(Channels.Music, MixNames.Creator, 25);
        rig.Mixer.Step();
        Assert.Equal(1f, rig.Backend.Sessions[0].Volume, 3); // chrome пока в Game, музыку не трогали

        Assert.True(rig.Mixer.AssignApp("chrome.exe", Channels.Music));
        rig.Mixer.Step();

        Assert.Equal(Channels.Music, rig.App("chrome").Channel);
        Assert.Equal(0.25f, rig.Backend.Sessions[0].Volume, 3);
    }

    [Fact]
    public void Assign_rejects_unknown_channel_and_microphone()
    {
        using var rig = new Rig();
        Assert.False(rig.Mixer.AssignApp("chrome", "nope"));
        Assert.False(rig.Mixer.AssignApp("chrome", Channels.Microphone));
        Assert.False(rig.Mixer.AssignApp("  ", Channels.Music));
    }

    [Fact]
    public void Several_sessions_of_one_app_appear_as_one_app()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("c1", "chrome", 0.3f));
        rig.Backend.Sessions.Add(Session("c2", "chrome", 0.6f));
        rig.Tick();

        var apps = rig.Mixer.GetState().Apps;
        Assert.Single(apps);
        Assert.Equal(60, apps[0].Volume); // максимум из сессий
    }

    // ------------------------------------------------------------ микрофон

    [Fact]
    public void Microphone_volume_is_set_on_the_device()
    {
        using var rig = new Rig();
        rig.Tick();
        Assert.Equal(80, rig.Channel(Channels.Microphone).Creator);
        Assert.True(rig.Channel(Channels.Microphone).Available);

        rig.Mixer.SetVolume(Channels.Microphone, MixNames.Creator, 35);
        rig.Mixer.Step();

        Assert.Equal(0.35f, rig.Backend.Mic!.Volume, 3);
        Assert.Equal(35, rig.Channel(Channels.Microphone).Creator);
    }

    [Fact]
    public void Missing_microphone_marks_the_channel_unavailable()
    {
        using var rig = new Rig();
        rig.Backend.Mic = null;
        rig.Tick();

        Assert.False(rig.Channel(Channels.Microphone).Available);
        Assert.False(rig.Channel(Channels.LineIn).Available);
    }

    // ------------------------------------------------------------ уровни сигнала

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(1f, 100)]
    [InlineData(0.1f, 67)]   // -20 dB
    [InlineData(0.001f, 0)]  // -60 dB, нижняя граница шкалы
    [InlineData(2f, 100)]
    [InlineData(float.NaN, 0)]
    public void Peak_to_level_uses_a_minus_60_db_scale(float peak, int expected) =>
        Assert.Equal(expected, VuMath.PeakToLevel(peak));

    [Fact]
    public void Vu_is_sampled_only_with_subscribers_and_takes_the_loudest_app_per_channel()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("d1", "discord"));
        rig.Backend.Sessions.Add(Session("t1", "telegram"));
        rig.Backend.Sessions.Add(Session("g1", "game"));
        rig.Backend.Peaks["d1"] = 0.1f;
        rig.Backend.Peaks["t1"] = 1f;
        rig.Backend.MicPeak = 0.1f;
        VuSample? seen = null;
        rig.Mixer.VuSampled += s => seen = s;

        rig.Tick();
        Assert.Null(seen); // подписчиков нет

        rig.Mixer.SubscribeVu();
        rig.Tick();

        Assert.NotNull(seen);
        Assert.Equal(100, seen!.Levels[Channels.Chat]);
        Assert.Equal(0, seen.Levels[Channels.Game]);
        Assert.Equal(67, seen.Levels[Channels.Microphone]);
        Assert.Equal(0, seen.Levels[Channels.Music]);

        rig.Mixer.UnsubscribeVu();
        seen = null;
        rig.Tick();
        Assert.Null(seen);
    }

    [Fact]
    public void Master_meter_uses_output_endpoint_instead_of_microphone_or_session_maximum()
    {
        using var rig = new Rig();
        rig.Backend.OutputPeak = 0.01f;
        rig.Backend.MicPeak = 1f;
        rig.Backend.Sessions.Add(Session("s", "game"));
        rig.Backend.Peaks["s"] = 1f;
        VuSample? seen = null;
        rig.Mixer.VuSampled += value => seen = value;
        rig.Mixer.SubscribeVu();
        rig.Tick();
        Assert.Equal(VuMath.PeakToLevel(.01f), seen!.Levels["master"]);
        rig.Backend.OutputPeak = null;
        rig.Tick();
        Assert.False(seen!.Levels.ContainsKey("master"));
    }

    [Fact]
    public void Unsubscribe_never_goes_below_zero()
    {
        using var rig = new Rig();
        rig.Mixer.UnsubscribeVu();
        rig.Mixer.UnsubscribeVu();
        Assert.Equal(0, rig.Mixer.VuSubscribers);
        rig.Mixer.SubscribeVu();
        Assert.Equal(1, rig.Mixer.VuSubscribers);
    }

    // ------------------------------------------------------------ события, сохранение, сериализация

    [Fact]
    public void State_changed_fires_on_user_action_and_when_sessions_change_but_not_when_idle()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game"));
        rig.Tick();
        var events = 0;
        rig.Mixer.StateChanged += _ => events++;

        rig.Tick();
        Assert.Equal(0, events); // ничего не изменилось

        rig.Mixer.SetLink(true);
        Assert.Equal(1, events);

        rig.Backend.Sessions.Add(Session("g2", "newapp"));
        rig.Tick();
        Assert.True(events >= 2);
    }

    [Fact]
    public void Config_is_persisted_after_a_delay_not_on_every_change()
    {
        using var rig = new Rig();
        rig.Tick();
        rig.Persisted = 0;

        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, 10);
        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, 20);
        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, 30);
        rig.Now += 100;
        rig.Mixer.Step();
        Assert.Equal(0, rig.Persisted);

        rig.Now += 1500;
        rig.Mixer.Step();
        Assert.Equal(1, rig.Persisted);

        rig.Now += 5000;
        rig.Mixer.Step();
        Assert.Equal(1, rig.Persisted); // без новых изменений повторно не пишем
    }

    [Fact]
    public void Persisted_levels_survive_a_restart_but_keep_apps_untouched_until_they_appear()
    {
        var cfg = new MixerConfig();
        var backend = new FakeBackend();
        backend.Sessions.Add(Session("d1", "discord", 0.4f));
        long now = 0;
        var first = new MixerService(cfg, new object(), () => { }, () => backend, () => now);
        first.Initialize();
        now += 1100; first.Step();
        first.SetVolume(Channels.Chat, MixNames.Creator, 20);
        now += 1100; first.Step();
        first.Dispose();

        // повторный запуск с тем же конфигом, но приложение уже сидит на другой громкости
        var json = JsonSerializer.Serialize(cfg);
        var restored = JsonSerializer.Deserialize<MixerConfig>(json)!;
        var backend2 = new FakeBackend();
        backend2.Sessions.Add(Session("d9", "discord", 0.9f));
        var second = new MixerService(restored, new object(), () => { }, () => backend2, () => now);
        second.Initialize();
        now += 1100; second.Step();

        Assert.Equal(0.2f, backend2.Sessions[0].Volume, 3); // канал был тронут: громкость возвращается
        second.Dispose();
    }

    [Fact]
    public void Mixer_state_serializes_with_camel_case_and_expected_shape()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game", 0.5f));
        rig.Tick();

        var json = ProtocolJson.Serialize(rig.Mixer.GetState());
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("creator", root.GetProperty("activeMix").GetString());
        Assert.Equal("Test speakers", root.GetProperty("device").GetString());
        Assert.Equal(Channels.All.Count, root.GetProperty("channels").GetArrayLength());
        Assert.Equal("game", root.GetProperty("apps")[0].GetProperty("channel").GetString());
    }

    [Fact]
    public void Missing_audio_backend_leaves_an_empty_but_valid_mixer()
    {
        var cfg = new MixerConfig();
        var mixer = new MixerService(cfg, new object(), () => { }, () => throw new InvalidOperationException("no audio"));
        mixer.Initialize();
        mixer.Step();

        var state = mixer.GetState();
        Assert.Empty(state.Apps);
        Assert.False(state.Channels.First(c => c.Id == Channels.Microphone).Available);
        mixer.Dispose();
    }

    [Fact]
    public void Without_audio_the_vu_stream_still_runs_with_zero_levels()
    {
        long now = 0;
        var mixer = new MixerService(new MixerConfig(), new object(), () => { }, () => throw new InvalidOperationException("no audio"), () => now);
        mixer.Initialize();
        VuSample? seen = null;
        mixer.VuSampled += s => seen = s;

        mixer.SubscribeVu();
        now += 100;
        mixer.Step();

        Assert.NotNull(seen);
        Assert.Equal(Channels.All.Count, seen!.Levels.Count);
        Assert.All(seen.Levels.Values, v => Assert.Equal(0, v));
        mixer.Dispose();
    }

    [Fact]
    public void Backend_failures_do_not_break_the_loop()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("g1", "game"));
        rig.Tick();
        rig.Backend.Sessions.Clear(); // сессия исчезла, а команда на неё ещё в очереди

        rig.Mixer.SetVolume(Channels.Game, MixNames.Creator, 40);
        var ex = Record.Exception(() => rig.Tick());

        Assert.Null(ex);
    }

    [Fact]
    public void Dispose_releases_the_backend()
    {
        var rig = new Rig();
        rig.Dispose();
        Assert.True(rig.Backend.Disposed);
    }

    [Fact]
    public void SetDefaultDevice_UpdatesStateAndDevices()
    {
        using var rig = new Rig();
        rig.Tick();

        var state = rig.Mixer.GetState();
        Assert.NotNull(state.Devices);
        Assert.Equal(3, state.Devices.Count);
        Assert.True(state.Devices.First(d => d.Id == "dev-1").IsDefault);

        var success = rig.Mixer.SetDefaultDevice("dev-2");
        Assert.True(success);

        rig.Tick();
        var updated = rig.Mixer.GetState();
        Assert.True(updated.Devices!.First(d => d.Id == "dev-2").IsDefault);
        Assert.False(updated.Devices!.First(d => d.Id == "dev-1").IsDefault);
    }

    [Fact]
    public void SetAudienceDevice_PersistsAndReportsInState()
    {
        using var rig = new Rig();
        rig.Tick();

        Assert.Null(rig.Mixer.GetState().AudienceDeviceId);

        rig.Mixer.SetAudienceDevice("dev-vbcable");
        Assert.Equal("dev-vbcable", rig.Mixer.GetState().AudienceDeviceId);
        Assert.Equal("dev-vbcable", rig.Cfg.AudienceDeviceId);

        // Сброс устройства Audience
        rig.Mixer.SetAudienceDevice(null);
        Assert.Null(rig.Mixer.GetState().AudienceDeviceId);
        Assert.Null(rig.Cfg.AudienceDeviceId);
    }

    [Fact]
    public void SetDeviceVolume_UpdatesDeviceInBackend()
    {
        using var rig = new Rig();
        rig.Tick();

        rig.Mixer.SetDeviceVolume("dev-2", 0.5f, true);
        Assert.Empty(rig.Backend.DeviceCalls); // WS-поток не обращается к COM.
        rig.Mixer.Step();
        Assert.Contains(rig.Backend.DeviceCalls, c => c.DeviceId == "dev-2" && c.Volume == 0.5f && c.Muted == true);
        var device = rig.Mixer.GetDevices().Single(d => d.Id == "dev-2");
        Assert.Equal(0.5f, device.Volume);
        Assert.True(device.Muted);
    }

    [Fact]
    public void Hardware_main_volume_and_mute_are_published_in_100ms_without_reenumerating_sessions()
    {
        using var rig = new Rig();
        rig.Tick();
        var reads = rig.Backend.SessionReads;
        var events = 0;
        rig.Mixer.StateChanged += _ => events++;
        rig.Backend.Devices[0] = rig.Backend.Devices[0] with { Volume = 0.62f, Muted = true };
        rig.Now += 100;
        rig.Mixer.Step();
        var main = rig.Mixer.GetDevices().Single(d => d.IsDefault);
        Assert.Equal(0.62f, main.Volume);
        Assert.True(main.Muted);
        Assert.Equal(reads, rig.Backend.SessionReads);
        Assert.Equal(1, events);
        rig.Now += 100;
        rig.Mixer.Step();
        Assert.Equal(1, events); // Без изменений не пересылаем всю панель.
        Assert.Empty(rig.Backend.DeviceCalls); // Внешнее изменение не отражается назад в драйвер.
    }

    [Fact]
    public void Main_volume_gesture_coalesces_writes_and_preserves_app_and_audience_levels()
    {
        using var rig = new Rig();
        rig.Backend.Sessions.Add(Session("music", "spotify", 0.4f));
        rig.Tick();
        rig.Mixer.SetDeviceVolume("dev-1", 0.50f, null);
        rig.Mixer.SetDeviceVolume("dev-1", 0.60f, null);
        rig.Mixer.SetDeviceVolume("dev-1", null, true);
        Assert.Empty(rig.Backend.DeviceCalls);
        rig.Mixer.Step();
        Assert.Equal(("dev-1", (float?)0.60f, (bool?)true), Assert.Single(rig.Backend.DeviceCalls));
        Assert.Equal(0.60f, rig.Mixer.GetDevices().Single(d => d.IsDefault).Volume);
        Assert.Equal(0.4f, rig.Backend.Sessions[0].Volume);
        Assert.Empty(rig.Backend.Calls);
        Assert.False(rig.Channel(Channels.Music).Engaged);
        Assert.Equal(100, rig.Channel(Channels.Music).Audience);
    }

    [Fact]
    public void Main_follows_a_new_default_without_copying_the_old_devices_volume()
    {
        using var rig = new Rig();
        rig.Tick();
        rig.Backend.SetDefaultDevice("dev-2");
        rig.Tick();
        rig.Backend.Devices[1] = rig.Backend.Devices[1] with { Volume = 0.35f };
        rig.Now += 100;
        rig.Mixer.Step();
        Assert.Equal("dev-2", rig.Mixer.GetDevices().Single(d => d.IsDefault).Id);
        Assert.Equal(0.35f, rig.Mixer.GetDevices().Single(d => d.IsDefault).Volume);
        Assert.Equal(1f, rig.Mixer.GetDevices().Single(d => d.Id == "dev-1").Volume);
        Assert.Empty(rig.Backend.DeviceCalls);
    }

    [Fact]
    public void Main_rejects_invalid_numbers_and_unknown_devices()
    {
        using var rig = new Rig();
        rig.Tick();
        rig.Mixer.SetDeviceVolume("missing", 0.4f, null);
        rig.Mixer.SetDeviceVolume("dev-1", float.NaN, null);
        rig.Mixer.SetDeviceVolume("dev-1", float.PositiveInfinity, null);
        rig.Mixer.Step();
        Assert.Empty(rig.Backend.DeviceCalls);
    }

    [Fact]
    public void Lost_amplifier_control_is_reported_and_cannot_fall_back_to_Windows_volume()
    {
        using var rig = new Rig();
        rig.Backend.Devices[0] = rig.Backend.Devices[0] with { Volume = 8f / 30, VolumeSource = "sinilink" };
        rig.Tick();
        rig.Backend.Devices[0] = rig.Backend.Devices[0] with { VolumeAvailable = false };
        rig.Now += 100;
        rig.Mixer.Step();
        var main = rig.Mixer.GetDevices().Single(d => d.IsDefault);
        Assert.False(main.VolumeAvailable);
        Assert.Equal("sinilink", main.VolumeSource);
        rig.Mixer.SetDeviceVolume(main.Id, 0.5f, null);
        rig.Mixer.Step();
        Assert.Empty(rig.Backend.DeviceCalls);
    }
}
