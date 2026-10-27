using System.Text.Json;
using DeckPanel.Core.Models;
using DeckPanel.Core.Monitors;
using DeckPanel.Core.Protocol;

namespace DeckPanel.Tests;

public class MonitorsServiceTests
{
    private sealed class FakeBackend : IMonitorBackend
    {
        public List<DisplayMonitor> Monitors = new();
        public string? Topology = DisplayTopologies.Extend;
        public string? CapturedConfig = "captured-config";
        public bool ConfigIsValid = true;
        public bool ApplyConfigSucceeds = true;
        public bool SetTopologySucceeds = true;
        public bool ThrowOnGet;
        public bool ThrowOnSet;

        public int GetMonitorsCalls;
        public int DdcReads;
        public readonly List<(string Id, int Value)> Brightness = new();
        public readonly List<(string Id, int Value)> Contrast = new();
        public readonly List<(string Id, int Code)> Input = new();
        public readonly List<string> TopologyCalls = new();
        public readonly List<string> ValidateCalls = new();
        public readonly List<string> ApplyCalls = new();
        public bool Disposed;

        public IReadOnlyList<DisplayMonitor> GetMonitors(bool readDdc)
        {
            GetMonitorsCalls++;
            if (ThrowOnGet) throw new InvalidOperationException("enumeration failed");
            if (readDdc) DdcReads++;
            // как настоящий бэкенд: без readDdc поля DDC не заполняются
            return Monitors.Select(m => readDdc ? m : m with
            {
                Brightness = null, Contrast = null, ActiveInput = null,
                SupportedCapabilities = Array.Empty<string>(), Inputs = Array.Empty<MonitorInputDef>(),
            }).ToList();
        }

        public bool SetBrightness(string id, int v) { Guard(); Brightness.Add((id, v)); return true; }
        public bool SetContrast(string id, int v) { Guard(); Contrast.Add((id, v)); return true; }
        public bool SetInput(string id, int code) { Guard(); Input.Add((id, code)); return true; }
        public string? GetCurrentTopology() => Topology;

        public bool SetTopology(string topology)
        {
            Guard();
            TopologyCalls.Add(topology);
            if (!SetTopologySucceeds) return false;
            Topology = topology;
            return true;
        }

        public string? CaptureCurrentConfig() => CapturedConfig;

        public bool ValidateConfig(string encodedConfig) { ValidateCalls.Add(encodedConfig); return ConfigIsValid; }

        public bool ApplyConfig(string encodedConfig) { Guard(); ApplyCalls.Add(encodedConfig); return ApplyConfigSucceeds; }

        private void Guard()
        {
            if (ThrowOnSet) throw new InvalidOperationException("hardware error");
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class Rig : IDisposable
    {
        public readonly MonitorsConfig Cfg = new();
        public readonly FakeBackend Backend = new();
        public readonly MonitorsService Service;
        public long Now = 10_000;
        public int Persisted;

        public Rig(bool withDefaults = true)
        {
            if (withDefaults)
            {
                Backend.Monitors.Add(Ddc("A", "Dell U2720Q", brightness: 40, contrast: 75));
                Backend.Monitors.Add(NoDdc("B", "SONY TV"));
            }
            Service = new MonitorsService(Cfg, new object(), () => Persisted++, () => Backend, () => Now);
            Service.Initialize();
        }

        public void Tick(int ms = 100)
        {
            Now += ms;
            Service.Step();
        }

        public DisplayMonitor Monitor(string id) => Service.GetState().Monitors.First(m => m.Id == id);
        public void Dispose() => Service.Dispose();
    }

    private static readonly IReadOnlyList<MonitorInputDef> Inputs = new[]
    {
        new MonitorInputDef(15, "DisplayPort 1"),
        new MonitorInputDef(17, "HDMI 1"),
    };

    private static DisplayMonitor Ddc(string id, string name, int brightness, int contrast, int input = 17) =>
        new(id, name, false, brightness, contrast,
            new[] { MonitorCapabilities.Brightness, MonitorCapabilities.Contrast, MonitorCapabilities.Input },
            Inputs, input, true);

    private static DisplayMonitor NoDdc(string id, string name) =>
        new(id, name, false, null, null, Array.Empty<string>(), Array.Empty<MonitorInputDef>(), null, true);

    private static int Refresh => (int)MonitorsService.RefreshInterval.TotalMilliseconds + 100;

    // ------------------------------------------------------------ состав мониторов и DDC

    [Fact]
    public void Initialize_reads_monitors_with_ddc_once()
    {
        using var rig = new Rig();

        var state = rig.Service.GetState();

        Assert.Equal(2, state.Monitors.Count);
        Assert.Equal(40, rig.Monitor("A").Brightness);
        Assert.Contains(MonitorCapabilities.Brightness, rig.Monitor("A").SupportedCapabilities);
        Assert.Empty(rig.Monitor("B").SupportedCapabilities);
        Assert.Equal(DisplayTopologies.Extend, state.CurrentTopology);
        Assert.Equal(1, rig.Backend.DdcReads);
    }

    [Fact]
    public void Periodic_refresh_does_not_poll_ddc_again()
    {
        // на телевизоре каждый запрос DDC ждёт таймаута, а часть мониторов мигает от частых запросов
        using var rig = new Rig();
        for (var i = 0; i < 5; i++) rig.Tick(Refresh);

        Assert.Equal(1, rig.Backend.DdcReads);
        Assert.True(rig.Backend.GetMonitorsCalls >= 6);
        Assert.Equal(40, rig.Monitor("A").Brightness);      // значение осталось из кэша
        Assert.Contains(MonitorCapabilities.Brightness, rig.Monitor("A").SupportedCapabilities);
    }

    [Fact]
    public void A_newly_connected_monitor_gets_its_ddc_read()
    {
        using var rig = new Rig();
        rig.Backend.Monitors.Add(Ddc("C", "LG 27", brightness: 10, contrast: 50));

        rig.Tick(Refresh);

        Assert.Equal(2, rig.Backend.DdcReads);
        Assert.Equal(10, rig.Monitor("C").Brightness);
    }

    [Fact]
    public void Explicit_refresh_rereads_ddc()
    {
        using var rig = new Rig();
        rig.Backend.Monitors[0] = rig.Backend.Monitors[0] with { Brightness = 90 }; // изменили кнопками монитора

        rig.Service.RequestRefresh(readDdc: true);
        rig.Tick();

        Assert.Equal(90, rig.Monitor("A").Brightness);
    }

    [Fact]
    public void A_failing_enumeration_keeps_the_previous_list()
    {
        using var rig = new Rig();
        rig.Backend.ThrowOnGet = true;

        var ex = Record.Exception(() => rig.Tick(Refresh));

        Assert.Null(ex);
        Assert.Equal(2, rig.Service.GetState().Monitors.Count);
    }

    // ------------------------------------------------------------ яркость, контраст, вход

    [Fact]
    public void Brightness_is_updated_immediately_and_written_after_a_pause()
    {
        using var rig = new Rig();

        Assert.True(rig.Service.SetBrightness("A", 70));
        Assert.Equal(70, rig.Monitor("A").Brightness);
        Assert.Empty(rig.Backend.Brightness);       // запись ждёт паузу

        rig.Tick();

        Assert.Equal(("A", 70), Assert.Single(rig.Backend.Brightness));
    }

    [Fact]
    public void Slider_movement_is_coalesced_into_the_last_value()
    {
        using var rig = new Rig();

        for (var v = 10; v <= 90; v += 10)
        {
            rig.Service.SetBrightness("A", v);
            rig.Tick(10); // быстрее паузы: не пишем
        }
        Assert.Empty(rig.Backend.Brightness);

        rig.Tick();

        Assert.Equal(("A", 90), Assert.Single(rig.Backend.Brightness));
    }

    [Fact]
    public void Brightness_and_contrast_are_clamped()
    {
        using var rig = new Rig();

        rig.Service.SetBrightness("A", 400);
        rig.Service.SetContrast("A", -9);
        rig.Tick();

        Assert.Equal(("A", 100), rig.Backend.Brightness.Single());
        Assert.Equal(("A", 0), rig.Backend.Contrast.Single());
    }

    [Fact]
    public void Unknown_or_unsupported_monitors_are_refused_without_touching_hardware()
    {
        using var rig = new Rig();

        Assert.False(rig.Service.SetBrightness("nope", 50));
        Assert.False(rig.Service.SetBrightness("B", 50));   // телевизор без DDC
        Assert.False(rig.Service.SetContrast("B", 50));
        rig.Tick();

        Assert.Empty(rig.Backend.Brightness);
        Assert.Empty(rig.Backend.Contrast);
        Assert.Null(rig.Monitor("B").Brightness);
    }

    [Fact]
    public void Only_listed_inputs_are_accepted()
    {
        using var rig = new Rig();

        Assert.True(rig.Service.SetInput("A", 15));
        Assert.False(rig.Service.SetInput("A", 99));   // произвольный код может оставить экран без сигнала
        Assert.False(rig.Service.SetInput("B", 15));   // у монитора нет входов по DDC
        Assert.False(rig.Service.SetInput("nope", 15));
        rig.Tick();

        Assert.Equal(("A", 15), Assert.Single(rig.Backend.Input));
        Assert.Equal(15, rig.Monitor("A").ActiveInput);
    }

    [Fact]
    public void Hardware_errors_do_not_crash_the_service()
    {
        using var rig = new Rig();
        rig.Backend.ThrowOnSet = true;
        rig.Service.SetBrightness("A", 50);
        rig.Service.SetInput("A", 15);

        var ex = Record.Exception(() => rig.Tick());

        Assert.Null(ex);
    }

    // ------------------------------------------------------------ топология

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("EXTEND")]
    public void Invalid_topologies_are_refused(string topology) =>
        Assert.False(new Rig().Service.SetTopology(topology));

    [Fact]
    public void Topology_change_runs_on_the_worker_and_reports_the_result()
    {
        using var rig = new Rig();

        Assert.True(rig.Service.SetTopology(DisplayTopologies.Clone));
        Assert.Empty(rig.Backend.TopologyCalls);       // вызывающий поток оборудование не трогает

        rig.Tick();

        Assert.Equal(new[] { DisplayTopologies.Clone }, rig.Backend.TopologyCalls);
        var state = rig.Service.GetState();
        Assert.Equal(DisplayTopologies.Clone, state.CurrentTopology);
        Assert.True(state.Notice!.Ok);
        Assert.Contains("дублирование", state.Notice.Message);
    }

    [Fact]
    public void Failed_topology_change_is_reported_with_a_reason_instead_of_a_wrong_error()
    {
        using var rig = new Rig();
        rig.Backend.SetTopologySucceeds = false;

        rig.Service.SetTopology(DisplayTopologies.External);
        rig.Tick();

        var notice = rig.Service.GetState().Notice!;
        Assert.False(notice.Ok);
        Assert.Contains("только второй экран", notice.Message);
        Assert.Equal(DisplayTopologies.Extend, rig.Service.GetState().CurrentTopology); // режим не поменялся
    }

    // ------------------------------------------------------------ профили

    [Fact]
    public void Saving_a_profile_stores_config_and_topology_and_persists()
    {
        using var rig = new Rig();

        Assert.True(rig.Service.SaveProfile("Игра"));

        var p = Assert.Single(rig.Cfg.Profiles);
        Assert.Equal("Игра", p.Name);
        Assert.Equal("captured-config", p.EncodedConfig);
        Assert.Equal(DisplayTopologies.Extend, p.Topology);
        Assert.Equal(p.Id, rig.Cfg.ActiveProfileId);
        Assert.True(rig.Persisted > 0);
    }

    [Fact]
    public void Saving_under_the_same_name_replaces_the_profile_and_trims_the_name()
    {
        using var rig = new Rig();
        rig.Service.SaveProfile("Игра");
        rig.Backend.CapturedConfig = "new-config";

        rig.Service.SaveProfile("  игра  ");

        var p = Assert.Single(rig.Cfg.Profiles);
        Assert.Equal("new-config", p.EncodedConfig);
    }

    [Fact]
    public void Profile_names_are_validated_and_limited()
    {
        using var rig = new Rig();

        Assert.False(rig.Service.SaveProfile(""));
        Assert.False(rig.Service.SaveProfile("   "));
        Assert.True(rig.Service.SaveProfile(new string('x', 100)));

        Assert.Equal(40, rig.Cfg.Profiles.Single().Name.Length);
    }

    [Fact]
    public void Applying_a_valid_profile_validates_first_then_applies()
    {
        using var rig = new Rig();
        rig.Service.SaveProfile("Игра");
        var id = rig.Cfg.Profiles[0].Id;

        Assert.True(rig.Service.ApplyProfile(id));
        Assert.Empty(rig.Backend.ApplyCalls);          // только очередь, оборудование не тронуто

        rig.Tick();

        Assert.Equal(new[] { "captured-config" }, rig.Backend.ValidateCalls);
        Assert.Equal(new[] { "captured-config" }, rig.Backend.ApplyCalls);
        var state = rig.Service.GetState();
        Assert.True(state.Notice!.Ok);
        Assert.Equal(id, state.ActiveProfileId);
    }

    [Fact]
    public void A_stale_snapshot_is_not_applied_and_falls_back_to_the_saved_topology()
    {
        // после перезагрузки идентификаторы видеоадаптеров в снимке устаревают
        using var rig = new Rig();
        rig.Service.SaveProfile("Работа");
        var id = rig.Cfg.Profiles[0].Id;
        rig.Cfg.Profiles[0].Topology = DisplayTopologies.Clone;
        rig.Backend.ConfigIsValid = false;

        rig.Service.ApplyProfile(id);
        rig.Tick();

        Assert.Empty(rig.Backend.ApplyCalls);                                   // устаревший снимок не применяем
        Assert.Equal(new[] { DisplayTopologies.Clone }, rig.Backend.TopologyCalls);
        var notice = rig.Service.GetState().Notice!;
        Assert.False(notice.Ok);                                                // это предупреждение, а не полный успех
        Assert.Contains("больше не подходит", notice.Message);
        Assert.Contains("Применён только режим", notice.Message);
    }

    [Fact]
    public void A_stale_snapshot_without_a_topology_is_reported_as_a_failure()
    {
        using var rig = new Rig();
        rig.Service.SaveProfile("Работа");
        rig.Cfg.Profiles[0].Topology = null;
        rig.Backend.ConfigIsValid = false;

        rig.Service.ApplyProfile(rig.Cfg.Profiles[0].Id);
        rig.Tick();

        Assert.Empty(rig.Backend.ApplyCalls);
        Assert.Empty(rig.Backend.TopologyCalls);
        Assert.False(rig.Service.GetState().Notice!.Ok);
    }

    [Fact]
    public void Rejected_apply_falls_back_to_topology()
    {
        using var rig = new Rig();
        rig.Service.SaveProfile("Игра");
        rig.Backend.ApplyConfigSucceeds = false;

        rig.Service.ApplyProfile(rig.Cfg.Profiles[0].Id);
        rig.Tick();

        Assert.Single(rig.Backend.ApplyCalls);
        Assert.Single(rig.Backend.TopologyCalls);
        Assert.False(rig.Service.GetState().Notice!.Ok);
    }

    [Fact]
    public void A_profile_without_any_layout_data_is_reported()
    {
        using var rig = new Rig();
        rig.Cfg.Profiles.Add(new DisplayProfileConfig { Id = "empty", Name = "Пустой" });

        rig.Service.ApplyProfile("empty");
        rig.Tick();

        var notice = rig.Service.GetState().Notice!;
        Assert.False(notice.Ok);
        Assert.Contains("нет данных", notice.Message);
    }

    [Fact]
    public void Unknown_profile_ids_are_refused()
    {
        using var rig = new Rig();

        Assert.False(rig.Service.ApplyProfile("nope"));
        Assert.False(rig.Service.DeleteProfile("nope"));
    }

    [Fact]
    public void Deleting_the_active_profile_clears_the_active_marker()
    {
        using var rig = new Rig();
        rig.Service.SaveProfile("Игра");
        var id = rig.Cfg.Profiles[0].Id;

        Assert.True(rig.Service.DeleteProfile(id));

        Assert.Empty(rig.Cfg.Profiles);
        Assert.Null(rig.Cfg.ActiveProfileId);
    }

    // ------------------------------------------------------------ отказоустойчивость

    [Fact]
    public void A_throwing_backend_factory_leaves_an_empty_valid_service()
    {
        var service = new MonitorsService(new MonitorsConfig(), new object(), () => { }, () => throw new InvalidOperationException("no wmi"));

        var ex = Record.Exception(() => { service.Initialize(); service.Step(); });

        Assert.Null(ex);
        Assert.Empty(service.GetState().Monitors);
        Assert.True(service.SetTopology(DisplayTopologies.Clone)); // команда просто остаётся в очереди
        service.Dispose();
    }

    [Fact]
    public void A_throwing_command_is_reported_and_does_not_stop_the_loop()
    {
        using var rig = new Rig();
        rig.Backend.ThrowOnSet = true;
        rig.Service.SetTopology(DisplayTopologies.Clone);

        var ex = Record.Exception(() => rig.Tick());

        Assert.Null(ex);
        Assert.False(rig.Service.GetState().Notice!.Ok);
    }

    // ------------------------------------------------------------ события и сериализация

    [Fact]
    public void State_changes_are_broadcast_but_an_idle_refresh_is_silent()
    {
        using var rig = new Rig();
        var events = 0;
        rig.Service.StateChanged += _ => events++;

        rig.Tick(Refresh);
        Assert.Equal(0, events);

        rig.Service.SetBrightness("A", 55);
        Assert.Equal(1, events);

        rig.Backend.Monitors.Add(NoDdc("C", "Новый"));
        rig.Tick(Refresh);
        Assert.True(events >= 2);
    }

    [Fact]
    public void State_serializes_with_camel_case_including_the_notice()
    {
        using var rig = new Rig();
        rig.Service.SetTopology(DisplayTopologies.Clone);
        rig.Tick();

        var json = ProtocolJson.Serialize(MonitorsMessage.From(rig.Service.GetState()));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("monitors", root.GetProperty("type").GetString());
        Assert.Equal(2, root.GetProperty("monitors").GetArrayLength());
        Assert.Equal("clone", root.GetProperty("currentTopology").GetString());
        Assert.True(root.GetProperty("notice").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Topology_names_are_described_for_users()
    {
        foreach (var t in new[] { DisplayTopologies.Internal, DisplayTopologies.Clone, DisplayTopologies.Extend, DisplayTopologies.External })
            Assert.NotEqual(t, DisplayTopologies.Describe(t));
        Assert.Equal("x", DisplayTopologies.Describe("x"));
    }

    [Fact]
    public void Dispose_releases_the_backend()
    {
        var rig = new Rig();
        rig.Dispose();
        Assert.True(rig.Backend.Disposed);
    }

    // ------------------------------------------------------------ связанная яркость и пресеты изображения

    [Fact]
    public void Linked_brightness_changes_every_monitor_that_supports_it()
    {
        using var rig = new Rig(withDefaults: false);
        rig.Backend.Monitors.Add(Ddc("A", "Dell", brightness: 40, contrast: 75));
        rig.Backend.Monitors.Add(Ddc("C", "LG", brightness: 20, contrast: 50));
        rig.Backend.Monitors.Add(NoDdc("B", "TV"));
        rig.Service.RequestRefresh(true);
        rig.Tick(Refresh);

        rig.Service.SetBrightness("A", 60);
        Assert.Equal(60, rig.Monitor("A").Brightness);
        Assert.Equal(20, rig.Monitor("C").Brightness);                 // без связи второй монитор не трогается

        rig.Service.SetLinkBrightness(true);
        Assert.True(rig.Service.GetState().LinkBrightness);
        rig.Service.SetBrightness("A", 70);                           // A: 60 → 70 (+10), C: 20 → 30: разница между мониторами сохраняется
        Assert.Equal(70, rig.Monitor("A").Brightness);
        Assert.Equal(30, rig.Monitor("C").Brightness);
        Assert.Null(rig.Monitor("B").Brightness);

        Assert.Equal(70, rig.Service.MatchBrightness());              // «выровнять»: все как у основного/первого
        Assert.Equal(70, rig.Monitor("C").Brightness);
    }

    [Fact]
    public void Image_presets_store_and_restore_brightness_contrast_and_input()
    {
        using var rig = new Rig();
        Assert.True(rig.Service.SaveImagePreset("Ночь"));
        rig.Service.SetBrightness("A", 90);
        rig.Service.SetContrast("A", 10);
        Assert.Equal(90, rig.Monitor("A").Brightness);

        Assert.Equal("Ночь", rig.Service.ApplyImagePreset("ночь"));            // регистр не важен
        Assert.Equal(40, rig.Monitor("A").Brightness);
        Assert.Equal(75, rig.Monitor("A").Contrast);

        rig.Service.SetBrightness("A", 55);
        Assert.True(rig.Service.SaveImagePreset("ночь"));                        // то же имя обновляет пресет, а не плодит копии
        Assert.Single(rig.Service.GetState().ImagePresets!);
        Assert.Equal("Ночь", rig.Service.ApplyImagePreset("ноч"));               // достаточно части названия
        Assert.Null(rig.Service.ApplyImagePreset("кино"));

        var id = rig.Service.GetState().ImagePresets![0].Id;
        Assert.True(rig.Service.DeleteImagePreset(id));
        Assert.Empty(rig.Service.GetState().ImagePresets!);
    }

    [Fact]
    public void Brightness_steps_clamp_and_target_the_chosen_monitors()
    {
        using var rig = new Rig(withDefaults: false);
        rig.Backend.Monitors.Add(Ddc("A", "Dell", brightness: 95, contrast: 75) with { IsPrimary = true });
        rig.Backend.Monitors.Add(Ddc("C", "LG", brightness: 20, contrast: 50));
        rig.Service.RequestRefresh(true);
        rig.Tick(Refresh);

        Assert.Equal(100, rig.Service.AdjustBrightness(10, "primary"));
        Assert.Equal(20, rig.Monitor("C").Brightness);
        Assert.Equal(10, rig.Service.AdjustBrightness(-10, "secondary"));
        Assert.Equal(1, rig.Service.SetImage(MonitorCapabilities.Contrast, 33, "primary"));
        Assert.Equal(33, rig.Monitor("A").Contrast);
        Assert.Equal(2, rig.Service.SetImage(MonitorCapabilities.Brightness, 50));
    }
}
