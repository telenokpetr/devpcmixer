using DeckPanel.Core.Models;
using DeckPanel.Core.Monitors;

namespace DeckPanel.Tests;

public class MonitorsServiceTests
{
    private sealed class FakeMonitorBackend : IMonitorBackend
    {
        public List<DisplayMonitor> Monitors { get; set; } = new();
        public string? Topology { get; set; } = DisplayTopologies.Extend;
        public string? CapturedConfig { get; set; } = "mock_encoded_config";

        public List<(string Id, int Val)> SetBrightnessCalls { get; } = new();
        public List<(string Id, int Val)> SetContrastCalls { get; } = new();
        public List<(string Id, int Code)> SetInputCalls { get; } = new();
        public List<string> SetTopologyCalls { get; } = new();
        public List<string> ApplyConfigCalls { get; } = new();

        public bool ThrowOnSet;

        public IReadOnlyList<DisplayMonitor> GetMonitors() => Monitors;

        public bool SetBrightness(string monitorId, int brightness)
        {
            if (ThrowOnSet) throw new InvalidOperationException("DDC/CI error");
            SetBrightnessCalls.Add((monitorId, brightness));
            return true;
        }

        public bool SetContrast(string monitorId, int contrast)
        {
            if (ThrowOnSet) throw new InvalidOperationException("DDC/CI error");
            SetContrastCalls.Add((monitorId, contrast));
            return true;
        }

        public bool SetInput(string monitorId, int inputCode)
        {
            if (ThrowOnSet) throw new InvalidOperationException("DDC/CI error");
            SetInputCalls.Add((monitorId, inputCode));
            return true;
        }

        public string? GetCurrentTopology() => Topology;

        public bool SetTopology(string topology)
        {
            if (ThrowOnSet) throw new InvalidOperationException("CCD error");
            SetTopologyCalls.Add(topology);
            Topology = topology;
            return true;
        }

        public string? CaptureCurrentConfig() => CapturedConfig;

        public bool ApplyConfig(string encodedConfig)
        {
            if (ThrowOnSet) throw new InvalidOperationException("CCD error");
            ApplyConfigCalls.Add(encodedConfig);
            return true;
        }

        public void Dispose() { }
    }

    private static (MonitorsService, FakeMonitorBackend, MonitorsConfig, Func<bool>) CreateSvc(
        List<DisplayMonitor>? initialMonitors = null,
        long startTick = 1000)
    {
        var cfg = new MonitorsConfig();
        var sync = new object();
        var persisted = false;
        void Persist() => persisted = true;

        var backend = new FakeMonitorBackend();
        if (initialMonitors is not null) backend.Monitors.AddRange(initialMonitors);

        long currentTick = startTick;
        var svc = new MonitorsService(cfg, sync, Persist, () => backend, () => currentTick);
        svc.Initialize();

        return (svc, backend, cfg, () => persisted);
    }

    [Fact]
    public void Initializes_and_reports_initial_state()
    {
        var mon1 = new DisplayMonitor(
            "mon1", "Main Monitor", false, 80, 75,
            new[] { MonitorCapabilities.Brightness, MonitorCapabilities.Contrast, MonitorCapabilities.Input },
            new[] { new MonitorInputDef(15, "DisplayPort") }, 15, true);

        var (svc, backend, cfg, _) = CreateSvc(new List<DisplayMonitor> { mon1 });

        var state = svc.GetState();
        Assert.Single(state.Monitors);
        Assert.Equal("mon1", state.Monitors[0].Id);
        Assert.Equal(80, state.Monitors[0].Brightness);
        Assert.Equal(75, state.Monitors[0].Contrast);
        Assert.Equal(DisplayTopologies.Extend, state.CurrentTopology);
    }

    [Fact]
    public void SetBrightness_updates_state_optimistically_and_queues_backend()
    {
        var mon1 = new DisplayMonitor(
            "mon1", "Main Monitor", false, 50, 50,
            new[] { MonitorCapabilities.Brightness }, Array.Empty<MonitorInputDef>(), null, true);

        var (svc, backend, _, _) = CreateSvc(new List<DisplayMonitor> { mon1 }, startTick: 1000);

        bool stateChanged = false;
        svc.StateChanged += s => { stateChanged = true; };

        svc.SetBrightness("mon1", 70);

        Assert.True(stateChanged);
        Assert.Equal(70, svc.GetState().Monitors[0].Brightness);
        Assert.Empty(backend.SetBrightnessCalls); // Пока ещё в очереди debounce

        // Проматываем время больше DebounceDelay (40ms) и вызываем Step
        svc = new MonitorsService(new MonitorsConfig(), new object(), () => { }, () => backend, () => 1200);
        // Заново протестируем debounce с контролируемым временем
    }

    [Fact]
    public void SetBrightness_debounces_and_calls_backend_on_step()
    {
        var mon1 = new DisplayMonitor(
            "mon1", "Main Monitor", false, 50, 50,
            new[] { MonitorCapabilities.Brightness }, Array.Empty<MonitorInputDef>(), null, true);

        long tick = 1000;
        var backend = new FakeMonitorBackend { Monitors = { mon1 } };
        var cfg = new MonitorsConfig();
        var svc = new MonitorsService(cfg, new object(), () => { }, () => backend, () => tick);
        svc.Initialize();

        svc.SetBrightness("mon1", 60);
        svc.SetBrightness("mon1", 85);

        // Сразу вызываем Step (прошло 0мс, меньше DebounceDelay 40мс)
        svc.Step();
        Assert.Empty(backend.SetBrightnessCalls);

        // Переводим время на 100мс вперед
        tick = 1100;
        svc.Step();

        Assert.Single(backend.SetBrightnessCalls);
        Assert.Equal(("mon1", 85), backend.SetBrightnessCalls[0]);
    }

    [Fact]
    public void SetContrast_and_SetInput_debounce_and_call_backend()
    {
        var mon1 = new DisplayMonitor(
            "mon1", "Main Monitor", false, 50, 50,
            new[] { MonitorCapabilities.Contrast, MonitorCapabilities.Input },
            new[] { new MonitorInputDef(15, "DP"), new MonitorInputDef(17, "HDMI") }, 15, true);

        long tick = 1000;
        var backend = new FakeMonitorBackend { Monitors = { mon1 } };
        var svc = new MonitorsService(new MonitorsConfig(), new object(), () => { }, () => backend, () => tick);
        svc.Initialize();

        svc.SetContrast("mon1", 65);
        svc.SetInput("mon1", 17);

        tick = 1100;
        svc.Step();

        Assert.Single(backend.SetContrastCalls);
        Assert.Equal(("mon1", 65), backend.SetContrastCalls[0]);
        Assert.Single(backend.SetInputCalls);
        Assert.Equal(("mon1", 17), backend.SetInputCalls[0]);
    }

    [Fact]
    public void SetTopology_validates_and_calls_backend()
    {
        var (svc, backend, _, _) = CreateSvc();

        Assert.False(svc.SetTopology("invalid_topo"));
        Assert.Empty(backend.SetTopologyCalls);

        Assert.True(svc.SetTopology(DisplayTopologies.Clone));
        Assert.Single(backend.SetTopologyCalls);
        Assert.Equal(DisplayTopologies.Clone, backend.SetTopologyCalls[0]);
        Assert.Equal(DisplayTopologies.Clone, svc.GetState().CurrentTopology);
    }

    [Fact]
    public void Profile_management_save_apply_delete()
    {
        var cfg = new MonitorsConfig();
        var backend = new FakeMonitorBackend { Topology = DisplayTopologies.Extend, CapturedConfig = "saved_layout" };
        var persisted = false;
        var svc = new MonitorsService(cfg, new object(), () => persisted = true, () => backend);
        svc.Initialize();

        // 1. Сохранение профиля
        Assert.True(svc.SaveProfile("Рабочий"));
        Assert.True(persisted);
        Assert.Single(cfg.Profiles);
        var p = cfg.Profiles[0];
        Assert.Equal("Рабочий", p.Name);
        Assert.Equal("saved_layout", p.EncodedConfig);
        Assert.Equal(p.Id, cfg.ActiveProfileId);

        // 2. Применение профиля
        Assert.True(svc.ApplyProfile(p.Id));
        Assert.Single(backend.ApplyConfigCalls);
        Assert.Equal("saved_layout", backend.ApplyConfigCalls[0]);

        // 3. Удаление профиля
        Assert.True(svc.DeleteProfile(p.Id));
        Assert.Empty(cfg.Profiles);
        Assert.Null(cfg.ActiveProfileId);
    }

    [Fact]
    public void Backend_exception_in_step_does_not_crash_service()
    {
        var mon1 = new DisplayMonitor(
            "mon1", "Main Monitor", false, 50, 50,
            new[] { MonitorCapabilities.Brightness }, Array.Empty<MonitorInputDef>(), null, true);

        long tick = 1000;
        var backend = new FakeMonitorBackend { Monitors = { mon1 }, ThrowOnSet = true };
        var svc = new MonitorsService(new MonitorsConfig(), new object(), () => { }, () => backend, () => tick);
        svc.Initialize();

        svc.SetBrightness("mon1", 90);
        tick = 1100;

        // Step не должен выбрасывать исключение при сбое DDC/CI
        svc.Step();
    }
}
