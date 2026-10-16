using DeckPanel.Core.Models;
using DeckPanel.Core.Monitors;

namespace DeckPanel.Tests;

/// <summary>Курсор, замок мыши, затемнение и основной монитор: команды, состояние для панели и защита от «застрявшего» экрана.</summary>
public class MonitorScreenToolsTests
{
    private sealed class Monitors : IMonitorBackend
    {
        public List<DisplayMonitor> List = new()
        {
            new("m1", "Left", false, null, null, Array.Empty<string>(), Array.Empty<MonitorInputDef>(), null, true, "\\\\.\\DISPLAY1", 0, 0, 1920, 1080, true),
            new("m2", "Right", false, null, null, Array.Empty<string>(), Array.Empty<MonitorInputDef>(), null, true, "\\\\.\\DISPLAY2", 1920, 0, 2560, 1440, false),
        };

        public IReadOnlyList<DisplayMonitor> GetMonitors(bool readDdc) => List.ToList();
        public bool SetBrightness(string monitorId, int brightness) => true;
        public bool SetContrast(string monitorId, int contrast) => true;
        public bool SetInput(string monitorId, int inputCode) => true;
        public string? GetCurrentTopology() => DisplayTopologies.Extend;
        public bool SetTopology(string topology) => true;
        public string? CaptureCurrentConfig() => null;
        public bool ValidateConfig(string encodedConfig) => true;
        public bool ApplyConfig(string encodedConfig) => true;
        public void Dispose() { }
    }

    private sealed class Screen : IScreenBackend
    {
        public readonly List<string> Log = new();
        public ScreenRect? Clip;
        public bool PrimaryResult = true;
        public bool Disposed;
        public ScreenRect? GetClip() => Clip;
        public bool MoveCursor(int x, int y) { Log.Add($"move {x},{y}"); return true; }
        public bool ClipCursor(ScreenRect? area) { Clip = area; Log.Add(area is null ? "unclip" : $"clip {area.X},{area.Y},{area.Width},{area.Height}"); return true; }
        public bool SetPrimary(string device) { Log.Add($"primary {device}"); return PrimaryResult; }
        public void SetDim(string device, ScreenRect area, int percent) => Log.Add($"dim {device} {percent}% {area.X},{area.Y},{area.Width},{area.Height}");
        public void ClearDim() => Log.Add("cleardim");
        public string? Foreground;
        public ScreenRect? ForegroundArea;
        public string? GetForegroundProcess() => Foreground;
        public ScreenRect? GetForegroundWindowArea() => ForegroundArea;

        public int MoveAppWindows(string processName, ScreenRect area, ISet<long> moved)
        {
            Log.Add($"windows {processName} -> {area.X},{area.Y}");
            return moved.Add(1) ? 1 : 0;
        }
        public void Dispose() => Disposed = true;
    }

    private sealed class Rig : IDisposable
    {
        public readonly Monitors Backend = new();
        public readonly Screen Screen = new();
        public readonly MonitorsService Service;
        public long Now = 10_000;

        public Rig()
        {
            Service = new MonitorsService(new MonitorsConfig(), new object(), () => { }, () => Backend, () => Now, () => Screen);
            Service.Initialize();
        }

        public void Tick(long ms = 1100)
        {
            Now += ms;
            Service.Step();
        }

        public DisplayMonitor Mon(string id) => Service.GetState().Monitors.First(m => m.Id == id);
        public void Dispose() => Service.Dispose();
    }

    [Fact]
    public void Cursor_goes_to_the_center_of_the_chosen_monitor()
    {
        using var rig = new Rig();
        Assert.True(rig.Service.MoveCursorTo("m2"));
        rig.Tick();
        Assert.Contains("move 3200,720", rig.Screen.Log);
    }

    [Fact]
    public void Locking_the_mouse_clips_it_to_the_monitor_and_shows_in_the_state()
    {
        using var rig = new Rig();
        Assert.True(rig.Service.LockCursor("m2"));
        rig.Tick();

        Assert.Equal(new ScreenRect(1920, 0, 2560, 1440), rig.Screen.Clip);
        Assert.True(rig.Mon("m2").CursorLocked);
        Assert.False(rig.Mon("m1").CursorLocked);

        Assert.True(rig.Service.LockCursor(null));
        rig.Tick();
        Assert.Null(rig.Screen.Clip);
        Assert.False(rig.Mon("m2").CursorLocked);
    }

    [Fact]
    public void Lock_is_restored_when_a_game_or_another_program_releases_it()
    {
        using var rig = new Rig();
        rig.Service.LockCursor("m1");
        rig.Tick();
        rig.Screen.Clip = new ScreenRect(0, 0, 4480, 1440); // программа сняла замок
        rig.Tick();
        Assert.Equal(new ScreenRect(0, 0, 1920, 1080), rig.Screen.Clip);
    }

    [Fact]
    public void Lock_is_released_when_the_monitor_disappears()
    {
        using var rig = new Rig();
        rig.Service.LockCursor("m2");
        rig.Tick();

        rig.Backend.List.RemoveAll(m => m.Id == "m2");
        rig.Service.RequestRefresh(readDdc: false);
        rig.Tick();

        Assert.Null(rig.Screen.Clip);
        Assert.DoesNotContain(rig.Service.GetState().Monitors, m => m.CursorLocked);
        Assert.False(rig.Service.GetState().Notice?.Ok ?? true);
    }

    [Fact]
    public void Dim_is_applied_clamped_and_reported_per_monitor()
    {
        using var rig = new Rig();
        Assert.True(rig.Service.SetDim("m1", 60));
        Assert.True(rig.Service.SetDim("m2", 250));
        rig.Tick();

        Assert.Contains("dim \\\\.\\DISPLAY1 60% 0,0,1920,1080", rig.Screen.Log);
        Assert.Contains("dim \\\\.\\DISPLAY2 100% 1920,0,2560,1440", rig.Screen.Log);
        Assert.Equal(60, rig.Mon("m1").Dim);
        Assert.Equal(100, rig.Mon("m2").Dim);

        Assert.True(rig.Service.SetDim("m1", 0));
        rig.Tick();
        Assert.Equal(0, rig.Mon("m1").Dim);
        Assert.Contains("dim \\\\.\\DISPLAY1 0% 0,0,1920,1080", rig.Screen.Log);
    }

    [Fact]
    public void Dim_follows_a_resolution_change()
    {
        using var rig = new Rig();
        rig.Service.SetDim("m1", 50);
        rig.Tick();
        rig.Screen.Log.Clear();

        rig.Backend.List[0] = rig.Backend.List[0] with { Width = 1280, Height = 720 };
        rig.Service.RequestRefresh(readDdc: false);
        rig.Tick();

        Assert.Contains("dim \\\\.\\DISPLAY1 50% 0,0,1280,720", rig.Screen.Log);
    }

    [Fact]
    public void Release_clears_every_dim_and_the_mouse_lock()
    {
        using var rig = new Rig();
        rig.Service.SetDim("m1", 100);
        rig.Service.LockCursor("m1");
        rig.Tick();

        rig.Service.ReleaseScreenTools();
        rig.Tick();

        Assert.Null(rig.Screen.Clip);
        Assert.Contains("cleardim", rig.Screen.Log);
        Assert.All(rig.Service.GetState().Monitors, m => { Assert.Equal(0, m.Dim); Assert.False(m.CursorLocked); });
    }

    [Fact]
    public void Disposing_the_service_leaves_a_clean_screen()
    {
        var rig = new Rig();
        rig.Service.SetDim("m1", 100);
        rig.Service.LockCursor("m1");
        rig.Tick();
        rig.Dispose();

        Assert.Null(rig.Screen.Clip);
        Assert.Contains("cleardim", rig.Screen.Log);
        Assert.True(rig.Screen.Disposed);
    }

    [Fact]
    public void Primary_monitor_is_switched_and_reported()
    {
        using var rig = new Rig();
        Assert.True(rig.Service.SetPrimary("m2"));
        rig.Tick();

        Assert.Contains("primary \\\\.\\DISPLAY2", rig.Screen.Log);
        Assert.True(rig.Service.GetState().Notice?.Ok);
        Assert.Contains("Right", rig.Service.GetState().Notice!.Message);
    }

    [Fact]
    public void Failed_primary_switch_is_reported_and_already_primary_does_nothing()
    {
        using var rig = new Rig();
        rig.Screen.PrimaryResult = false;
        rig.Service.SetPrimary("m2");
        rig.Tick();
        Assert.False(rig.Service.GetState().Notice?.Ok);

        rig.Screen.Log.Clear();
        Assert.True(rig.Service.SetPrimary("m1")); // m1 уже основной
        rig.Tick();
        Assert.DoesNotContain(rig.Screen.Log, l => l.StartsWith("primary"));
    }

    [Fact]
    public void Unknown_monitor_is_rejected_by_every_command()
    {
        using var rig = new Rig();
        Assert.False(rig.Service.MoveCursorTo("nope"));
        Assert.False(rig.Service.LockCursor("nope"));
        Assert.False(rig.Service.SetDim("nope", 50));
        Assert.False(rig.Service.SetPrimary("nope"));
    }

    [Fact]
    public void Service_without_a_screen_backend_reports_instead_of_crashing()
    {
        var backend = new Monitors();
        using var service = new MonitorsService(new MonitorsConfig(), new object(), () => { }, () => backend, () => 10_000);
        service.Initialize();
        Assert.True(service.MoveCursorTo("m1"));
        service.Step();
        Assert.False(service.GetState().Notice?.Ok ?? true);
    }

    // ------------------------------------------------------------ действия кнопок пульта

    private static Task<DeckPanel.Core.Actions.ActionResult> Run(Rig rig, string type, string? monitor = null) =>
        new DeckPanel.Core.Actions.ScreenActionHandler(rig.Service).ExecuteAsync(type,
            monitor is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["monitor"] = monitor });

    [Fact]
    public async Task Blank_action_toggles_a_black_screen_on_the_numbered_monitor()
    {
        using var rig = new Rig();
        Assert.True((await Run(rig, "monitor.blank_toggle", "2")).Success);
        rig.Tick();
        Assert.Equal(100, rig.Mon("m2").Dim);

        Assert.True((await Run(rig, "monitor.blank_toggle", "2")).Success);
        rig.Tick();
        Assert.Equal(0, rig.Mon("m2").Dim);
    }

    [Fact]
    public async Task Lock_action_locks_then_unlocks_whatever_is_locked()
    {
        using var rig = new Rig();
        await Run(rig, "monitor.lock_toggle", "1");
        rig.Tick();
        Assert.True(rig.Mon("m1").CursorLocked);

        await Run(rig, "monitor.lock_toggle", "2"); // что-то уже заперто: действие снимает замок
        rig.Tick();
        Assert.DoesNotContain(rig.Service.GetState().Monitors, m => m.CursorLocked);
    }

    [Fact]
    public async Task Cursor_next_cycles_through_the_monitors()
    {
        using var rig = new Rig();
        var handler = new DeckPanel.Core.Actions.ScreenActionHandler(rig.Service); // один обработчик помнит, на каком мониторе остановился
        var none = new Dictionary<string, string>();
        await handler.ExecuteAsync("monitor.cursor_next", none);
        await handler.ExecuteAsync("monitor.cursor_next", none);
        await handler.ExecuteAsync("monitor.cursor_next", none);
        rig.Tick();
        var moves = rig.Screen.Log.Where(l => l.StartsWith("move")).ToList();
        Assert.Equal(new[] { "move 960,540", "move 3200,720", "move 960,540" }, moves);
    }

    [Fact]
    public async Task Lock_active_locks_the_monitor_of_the_foreground_window_and_toggles_off()
    {
        using var rig = new Rig();
        rig.Screen.ForegroundArea = new ScreenRect(1920, 0, 2560, 1440);
        Assert.True((await Run(rig, "monitor.lock_active")).Success);
        rig.Tick();
        Assert.True(rig.Mon("m2").CursorLocked);
        Assert.Equal(new ScreenRect(1920, 0, 2560, 1440), rig.Screen.Clip);

        await Run(rig, "monitor.lock_active");              // повторное нажатие снимает замок
        rig.Tick();
        Assert.DoesNotContain(rig.Service.GetState().Monitors, m => m.CursorLocked);
        Assert.Null(rig.Screen.Clip);
    }

    [Fact]
    public async Task Primary_next_moves_the_primary_role_to_the_next_monitor()
    {
        using var rig = new Rig();
        var before = rig.Service.GetState().Monitors.First(m => m.IsPrimary).Id;
        Assert.True((await Run(rig, "monitor.primary_next")).Success);
        rig.Tick();
        Assert.Contains(rig.Screen.Log, l => l.StartsWith("primary"));
        Assert.NotNull(before);
    }

    [Fact]
    public async Task Topology_actions_validate_the_mode_and_cycle()
    {
        using var rig = new Rig();
        var handler = new DeckPanel.Core.Actions.ScreenActionHandler(rig.Service);
        Assert.False((await handler.ExecuteAsync("monitor.topology", new Dictionary<string, string> { ["mode"] = "bogus" })).Success);
        Assert.True((await handler.ExecuteAsync("monitor.topology", new Dictionary<string, string> { ["mode"] = "clone" })).Success);
        Assert.True((await handler.ExecuteAsync("monitor.topology_next", new Dictionary<string, string>())).Success);
    }

    [Fact]
    public async Task Release_action_and_bad_monitor_number()
    {
        using var rig = new Rig();
        Assert.False((await Run(rig, "monitor.blank_toggle", "9")).Success);
        Assert.False((await Run(rig, "monitor.nope")).Success);

        await Run(rig, "monitor.blank_toggle", "1");
        rig.Tick();
        Assert.True((await Run(rig, "monitor.release")).Success);
        rig.Tick();
        Assert.Equal(0, rig.Mon("m1").Dim);
    }

    [Fact]
    public void Screen_actions_are_not_allowed_to_run_directly_over_the_network()
    {
        Assert.False(DeckPanel.Core.Security.ActionPolicy.IsSafeForDirectRun("monitor.blank_toggle"));
    }

    // ------------------------------------------------------------ приложение привязано к монитору

    [Fact]
    public void Binding_an_app_moves_its_windows_to_the_monitor_and_remembers_it()
    {
        using var rig = new Rig();
        Assert.True(rig.Service.SetAppMonitor("Opera.exe", "m2"));
        rig.Tick();

        Assert.Contains("windows opera -> 1920,0", rig.Screen.Log);
        Assert.Equal("m2", rig.Service.GetState().AppMonitors!["opera"]);
    }

    [Fact]
    public void Windows_are_checked_periodically_so_new_windows_follow_the_app()
    {
        using var rig = new Rig();
        rig.Service.SetAppMonitor("opera", "m1");
        rig.Tick();
        rig.Screen.Log.Clear();

        rig.Tick(500);                 // слишком рано для следующей проверки
        Assert.DoesNotContain(rig.Screen.Log, l => l.StartsWith("windows"));
        rig.Tick(2500);
        Assert.Contains(rig.Screen.Log, l => l.StartsWith("windows opera"));
    }

    [Fact]
    public void Unbinding_stops_moving_windows()
    {
        using var rig = new Rig();
        rig.Service.SetAppMonitor("opera", "m1");
        rig.Tick();
        Assert.True(rig.Service.SetAppMonitor("opera", null));
        rig.Screen.Log.Clear();
        rig.Tick(3000);

        Assert.DoesNotContain(rig.Screen.Log, l => l.StartsWith("windows"));
        Assert.Empty(rig.Service.GetState().AppMonitors!);
    }

    [Fact]
    public void Binding_needs_a_known_monitor_and_a_name_and_waits_when_the_monitor_is_gone()
    {
        using var rig = new Rig();
        Assert.False(rig.Service.SetAppMonitor("opera", "nope"));
        Assert.False(rig.Service.SetAppMonitor("  ", "m1"));

        rig.Service.SetAppMonitor("opera", "m2");
        rig.Tick();
        rig.Backend.List.RemoveAll(m => m.Id == "m2");
        rig.Service.RequestRefresh(readDdc: false);
        rig.Tick();
        rig.Screen.Log.Clear();
        rig.Tick(3000);

        Assert.DoesNotContain(rig.Screen.Log, l => l.StartsWith("windows"));       // монитора нет: окна не трогаем
        Assert.Equal("m2", rig.Service.GetState().AppMonitors!["opera"]);          // привязка сохранилась до возвращения монитора
    }

    // ------------------------------------------------------------ мышь запирается на мониторе активного приложения

    [Fact]
    public void Mouse_is_locked_to_the_bound_monitor_while_the_app_is_in_front_and_freed_afterwards()
    {
        using var rig = new Rig();
        rig.Service.SetAppMonitor("game", "m2");
        rig.Service.SetAppMouseLock("game.exe", true);

        rig.Screen.Foreground = "browser";
        rig.Tick();
        Assert.Null(rig.Screen.Clip);                       // активно другое приложение

        rig.Screen.Foreground = "game";
        rig.Tick();
        Assert.Equal(new ScreenRect(1920, 0, 2560, 1440), rig.Screen.Clip);
        Assert.True(rig.Mon("m2").CursorLocked);

        rig.Screen.Foreground = "browser";
        rig.Tick();
        Assert.Null(rig.Screen.Clip);
        Assert.False(rig.Mon("m2").CursorLocked);
    }

    [Fact]
    public void Without_a_binding_the_monitor_of_the_active_window_is_used()
    {
        using var rig = new Rig();
        rig.Service.SetAppMouseLock("game", true);
        rig.Screen.Foreground = "game";
        rig.Screen.ForegroundArea = new ScreenRect(0, 0, 1920, 1080);
        rig.Tick();

        Assert.Equal(new ScreenRect(0, 0, 1920, 1080), rig.Screen.Clip);
        Assert.True(rig.Mon("m1").CursorLocked);
    }

    [Fact]
    public void Automatic_lock_does_not_release_a_lock_the_user_set_by_hand()
    {
        using var rig = new Rig();
        rig.Service.SetAppMouseLock("game", true);
        rig.Service.LockCursor("m1");
        rig.Screen.Foreground = "browser";
        rig.Tick();
        rig.Tick();
        Assert.Equal(new ScreenRect(0, 0, 1920, 1080), rig.Screen.Clip);
    }

    [Fact]
    public void Manual_unlock_beats_the_automatic_lock_until_another_app_comes_to_front()
    {
        using var rig = new Rig();
        rig.Service.SetAppMouseLock("game", true);
        rig.Screen.Foreground = "game";
        rig.Screen.ForegroundArea = new ScreenRect(0, 0, 1920, 1080);
        rig.Tick();
        Assert.NotNull(rig.Screen.Clip);

        rig.Service.LockCursor(null);
        rig.Tick();
        rig.Tick();
        Assert.Null(rig.Screen.Clip);                       // приложение всё ещё впереди, но замок не вернулся

        rig.Screen.Foreground = "browser";
        rig.Tick();
        rig.Screen.Foreground = "game";
        rig.Tick();
        Assert.NotNull(rig.Screen.Clip);                    // новое переключение на приложение снова запирает мышь
    }

    [Fact]
    public void Turning_the_option_off_stops_the_automatic_lock_and_the_list_is_in_the_state()
    {
        using var rig = new Rig();
        rig.Service.SetAppMouseLock("game", true);
        Assert.Contains("game", rig.Service.GetState().AppMouseLock!);
        rig.Screen.Foreground = "game";
        rig.Screen.ForegroundArea = new ScreenRect(0, 0, 1920, 1080);
        rig.Tick();
        Assert.NotNull(rig.Screen.Clip);

        rig.Service.SetAppMouseLock("game", false);
        rig.Tick();
        Assert.Null(rig.Screen.Clip);
        Assert.Empty(rig.Service.GetState().AppMouseLock!);
        Assert.False(rig.Service.SetAppMouseLock(" ", true));
    }
}
