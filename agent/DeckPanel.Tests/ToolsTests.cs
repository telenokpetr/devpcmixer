using DeckPanel.Core.Actions;
using DeckPanel.Core.Tools;

namespace DeckPanel.Tests;

public class HotkeyRegistrationParserTests
{
    [Theory]
    [InlineData("Ctrl+Alt+M", 0x3u, 0x4Du)]
    [InlineData("Ctrl+Shift+F5", 0x6u, 0x74u)]
    [InlineData("Win+Up", 0x8u, 0x26u)]
    [InlineData("F6", 0x0u, 0x75u)]            // функциональная клавиша допустима без модификаторов
    [InlineData("volume_mute", 0x0u, 0xADu)]   // как и медиаклавиши
    public void Valid_combinations_are_split_into_modifiers_and_key(string combo, uint mods, uint vk)
    {
        Assert.True(HotkeyParser.TryParseRegistration(combo, out var m, out var k, out var error), error);
        Assert.Equal(mods, m);
        Assert.Equal(vk, k);
    }

    [Theory]
    [InlineData("M")]            // обычная буква без модификатора перестала бы печататься
    [InlineData("Ctrl+Alt")]     // нет основной клавиши
    [InlineData("Ctrl+A+B")]     // две основные клавиши
    [InlineData("Ctrl+Escc")]    // опечатка
    [InlineData("")]
    public void Invalid_combinations_are_rejected_with_a_reason(string combo)
    {
        Assert.False(HotkeyParser.TryParseRegistration(combo, out _, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }
}

public class ToolsServiceTests
{
    private sealed class Runner : IScriptRunner
    {
        public readonly Dictionary<int, string> Alive = new();
        public readonly List<string> Log = new();
        public List<(string Path, int Pid)> External = new();
        private int _next = 1000;
        public string? Fail;

        public IReadOnlyList<string> SupportedExtensions { get; } = new[] { ".ahk", ".ps1" };

        public int? Start(string path, string args, out string? error)
        {
            error = Fail;
            if (Fail is not null) return null;
            var pid = _next++;
            Alive[pid] = path;
            Log.Add($"start {path} {args}".Trim());
            return pid;
        }

        public bool Stop(int pid) { Log.Add($"stop {pid}"); return Alive.Remove(pid) | External.RemoveAll(e => e.Pid == pid) > 0; }
        public IReadOnlyList<(string Path, int Pid)> FindRunning() => Alive.Select(kv => (kv.Value, kv.Key)).Concat(External).ToList();
        public bool IsRunning(int pid) => Alive.ContainsKey(pid) || External.Any(e => e.Pid == pid);
        public void Dispose() { }
    }

    private sealed class Clicker : IMouseClicker
    {
        public int Clicks;
        public string? Last;
        public void Click(string button) { Interlocked.Increment(ref Clicks); Last = button; }
    }

    private sealed class Hotkeys : IHotkeyBackend
    {
        public readonly Dictionary<int, (uint Mods, uint Vk)> Registered = new();
        public HashSet<uint> Busy = new();
        public event Action<int>? Pressed;
        public bool Register(int id, uint modifiers, uint virtualKey)
        {
            if (Busy.Contains(virtualKey)) return false;
            Registered[id] = (modifiers, virtualKey);
            return true;
        }
        public void UnregisterAll() => Registered.Clear();
        public void Press(int id) => Pressed?.Invoke(id);
        public void Dispose() { }
    }

    private sealed class Rig : IDisposable
    {
        public readonly ToolsConfig Cfg = new();
        public readonly Runner Runner = new();
        public readonly Clicker Clicker = new();
        public readonly Hotkeys Hotkeys = new();
        public readonly ToolsService Tools;
        public readonly string Dir = Path.Combine(Path.GetTempPath(), "deckpanel-tools-" + Guid.NewGuid().ToString("N"));
        public long Now = 10_000;
        public int Persisted;

        public Rig()
        {
            Directory.CreateDirectory(Dir);
            Tools = new ToolsService(Cfg, new object(), () => Persisted++, () => Runner, () => Clicker, () => Hotkeys, () => Now);
        }

        public string File(string name)
        {
            var p = Path.Combine(Dir, name);
            System.IO.File.WriteAllText(p, "; test");
            return p;
        }

        public void Tick() { Now += 4000; Tools.Step(); }

        public void Dispose()
        {
            Tools.Dispose();
            try { Directory.Delete(Dir, true); } catch (IOException) { }
        }
    }

    // ------------------------------------------------------------------ скрипты

    [Fact]
    public void Add_start_stop_a_script_and_it_survives_in_the_config()
    {
        using var rig = new Rig();
        rig.Tools.Initialize();
        var path = rig.File("wheel.ahk");

        var id = rig.Tools.AddScript(path);
        Assert.NotNull(id);
        Assert.Equal("wheel", rig.Cfg.Scripts.Single().Name);
        Assert.True(rig.Persisted > 0);

        Assert.True(rig.Tools.StartScript(id!));
        Assert.True(rig.Tools.GetState().Scripts.Single().Running);
        Assert.Equal("AutoHotkey", rig.Tools.GetState().Scripts.Single().Kind);

        Assert.True(rig.Tools.StopScript(id!));
        Assert.False(rig.Tools.GetState().Scripts.Single().Running);
        Assert.Contains(rig.Runner.Log, l => l.StartsWith("stop"));
    }

    [Fact]
    public void Starting_twice_does_not_run_two_copies_and_toggle_stops()
    {
        using var rig = new Rig();
        rig.Tools.Initialize();
        var id = rig.Tools.AddScript(rig.File("a.ahk"))!;
        rig.Tools.StartScript(id);
        rig.Tools.StartScript(id);
        Assert.Single(rig.Runner.Log, l => l.StartsWith("start"));

        rig.Tools.ToggleScript(id);
        Assert.False(rig.Tools.IsRunning(id));
        rig.Tools.ToggleScript(id);
        Assert.True(rig.Tools.IsRunning(id));
    }

    [Fact]
    public void Restart_stops_then_starts()
    {
        using var rig = new Rig();
        rig.Tools.Initialize();
        var id = rig.Tools.AddScript(rig.File("a.ahk"))!;
        rig.Tools.StartScript(id);
        rig.Runner.Log.Clear();
        Assert.True(rig.Tools.RestartScript(id));
        Assert.Equal(2, rig.Runner.Log.Count);
        Assert.StartsWith("stop", rig.Runner.Log[0]);
        Assert.StartsWith("start", rig.Runner.Log[1]);
    }

    [Fact]
    public void Bad_scripts_are_rejected_with_a_message()
    {
        using var rig = new Rig();
        rig.Tools.Initialize();
        Assert.Null(rig.Tools.AddScript(@"C:\nope\missing.ahk"));
        Assert.Null(rig.Tools.AddScript("relative.ahk"));
        Assert.Null(rig.Tools.AddScript(rig.File("note.txt")));
        Assert.Contains("не поддерживается", rig.Tools.GetState().Notice);
        Assert.Empty(rig.Cfg.Scripts);
    }

    [Fact]
    public void Adding_the_same_file_twice_returns_the_same_entry()
    {
        using var rig = new Rig();
        rig.Tools.Initialize();
        var path = rig.File("a.ahk");
        Assert.Equal(rig.Tools.AddScript(path), rig.Tools.AddScript(path.ToUpperInvariant().Replace(rig.Dir.ToUpperInvariant(), rig.Dir)));
        Assert.Single(rig.Cfg.Scripts);
    }

    [Fact]
    public void Script_started_outside_deckpanel_is_detected_and_then_managed()
    {
        using var rig = new Rig();
        var path = rig.File("autostart.ahk");
        rig.Runner.External.Add((path, 4242));
        rig.Tools.Initialize();
        rig.Tick();

        var detected = Assert.Single(rig.Tools.GetState().Detected);
        Assert.Equal(4242, detected.Pid);

        var id = rig.Tools.AddScript(path)!;
        rig.Tick();
        Assert.Empty(rig.Tools.GetState().Detected);
        var state = rig.Tools.GetState().Scripts.Single();
        Assert.True(state.Running);
        Assert.Equal(4242, state.Pid);

        Assert.True(rig.Tools.StopScript(id));
        Assert.Empty(rig.Runner.External);
    }

    [Fact]
    public void Autostart_scripts_start_with_the_agent()
    {
        using var rig = new Rig();
        rig.Cfg.Scripts.Add(new ScriptEntry { Name = "x", Path = rig.File("x.ahk"), AutoStart = true });
        rig.Cfg.Scripts.Add(new ScriptEntry { Name = "y", Path = rig.File("y.ahk"), AutoStart = false });
        rig.Tools.Initialize();
        Assert.Single(rig.Runner.Alive);
    }

    [Fact]
    public void Start_failure_is_reported_and_missing_file_is_flagged()
    {
        using var rig = new Rig();
        rig.Tools.Initialize();
        var id = rig.Tools.AddScript(rig.File("a.ahk"))!;
        rig.Runner.Fail = "AutoHotkey не установлен";
        Assert.False(rig.Tools.StartScript(id));
        Assert.Contains("AutoHotkey не установлен", rig.Tools.GetState().Notice);

        File.Delete(rig.Cfg.Scripts[0].Path);
        Assert.True(rig.Tools.GetState().Scripts.Single().Missing);
    }

    [Fact]
    public void Removing_a_script_keeps_the_process_running()
    {
        using var rig = new Rig();
        rig.Tools.Initialize();
        var id = rig.Tools.AddScript(rig.File("a.ahk"))!;
        rig.Tools.StartScript(id);
        Assert.True(rig.Tools.RemoveScript(id));
        Assert.Single(rig.Runner.Alive);
        Assert.False(rig.Tools.RemoveScript(id));
    }

    [Fact]
    public async Task Actions_find_scripts_by_name_and_report_unknown_ones()
    {
        using var rig = new Rig();
        rig.Tools.Initialize();
        rig.Tools.AddScript(rig.File("Wheel Work.ahk"));
        var handler = new ToolsActionHandler(rig.Tools);

        Assert.Contains("Wheel Work", handler.Descriptors.First(d => d.Type == "script.toggle").Parameters[0].Options!);
        Assert.True((await handler.ExecuteAsync("script.toggle", new Dictionary<string, string> { ["script"] = "wheel work" })).Success);
        Assert.True(rig.Tools.GetState().Scripts.Single().Running);
        Assert.True((await handler.ExecuteAsync("script.stop", new Dictionary<string, string> { ["script"] = "Wheel Work" })).Success);
        Assert.False((await handler.ExecuteAsync("script.start", new Dictionary<string, string> { ["script"] = "нет такого" })).Success);
        Assert.False((await handler.ExecuteAsync("script.start", new Dictionary<string, string>())).Success);
    }

    // ------------------------------------------------------------------ автокликер

    [Fact]
    public void Autoclicker_clicks_until_stopped_and_clamps_the_interval()
    {
        using var rig = new Rig();
        rig.Tools.Initialize();
        Assert.True(rig.Tools.ConfigureClicker(1, "right"));
        Assert.Equal(ToolsService.MinClickIntervalMs, rig.Cfg.AutoClicker.IntervalMs);

        Assert.True(rig.Tools.StartClicker());
        Thread.Sleep(250);
        rig.Tools.StopClicker();
        var clicks = rig.Clicker.Clicks;
        Assert.InRange(clicks, 3, 40);          // не чаще интервала в 10 мс
        Assert.Equal("right", rig.Clicker.Last);

        Thread.Sleep(100);
        Assert.Equal(clicks, rig.Clicker.Clicks); // после остановки щелчков нет
        Assert.False(rig.Tools.GetState().AutoClicker.Running);
    }

    [Fact]
    public void Autoclicker_rejects_an_unknown_button_and_toggle_flips_the_state()
    {
        using var rig = new Rig();
        rig.Tools.Initialize();
        Assert.False(rig.Tools.ConfigureClicker(100, "double"));

        Assert.True(rig.Tools.ToggleClicker());
        Assert.True(rig.Tools.GetState().AutoClicker.Running);
        Assert.True(rig.Tools.ToggleClicker());
        Assert.False(rig.Tools.GetState().AutoClicker.Running);
    }

    [Fact]
    public void Disposing_the_service_stops_the_autoclicker()
    {
        var rig = new Rig();
        rig.Tools.Initialize();
        rig.Tools.StartClicker();
        Thread.Sleep(80);
        rig.Dispose();
        var clicks = rig.Clicker.Clicks;
        Thread.Sleep(100);
        Assert.Equal(clicks, rig.Clicker.Clicks);
    }

    // ------------------------------------------------------------------ горячие клавиши

    [Fact]
    public void Hotkeys_are_registered_and_a_press_runs_the_action_with_its_parameters()
    {
        using var rig = new Rig();
        var ran = new List<(string Type, string? Script)>();
        rig.Tools.ExecuteAction = (type, p) => { ran.Add((type, p.GetValueOrDefault("script"))); return Task.FromResult(new ActionResult(true)); };
        rig.Tools.Initialize();

        var accepted = rig.Tools.SetHotkeys(new[]
        {
            new HotkeyBinding { Keys = "Ctrl+Alt+M", ActionType = "audio.mute_mic" },
            new HotkeyBinding { Keys = "F6", ActionType = "script.toggle", Params = { ["script"] = "wheel" } },
        });

        Assert.Equal(2, accepted);
        Assert.Equal(new (uint, uint)[] { (0x3 | HotkeyParser.ModNoRepeat, 0x4D), (HotkeyParser.ModNoRepeat, 0x75) }, rig.Hotkeys.Registered.OrderBy(k => k.Key).Select(k => k.Value));

        rig.Hotkeys.Press(2);
        SpinWait.SpinUntil(() => ran.Count > 0, 2000);
        Assert.Equal(("script.toggle", "wheel"), ran.Single());
        Assert.All(rig.Tools.GetState().Hotkeys, h => Assert.True(h.Registered));
    }

    [Fact]
    public void Bad_and_duplicate_hotkeys_are_dropped_with_reasons_and_busy_ones_are_flagged()
    {
        using var rig = new Rig();
        rig.Hotkeys.Busy.Add(0x75); // F6 занята другой программой
        rig.Tools.Initialize();

        var accepted = rig.Tools.SetHotkeys(new[]
        {
            new HotkeyBinding { Keys = "M", ActionType = "x" },                       // обычная клавиша
            new HotkeyBinding { Keys = "Ctrl+B", ActionType = "" },                   // нет действия
            new HotkeyBinding { Keys = "Ctrl+K", ActionType = "a" },
            new HotkeyBinding { Keys = "ctrl+k", ActionType = "b" },                  // дубликат
            new HotkeyBinding { Keys = "F6", ActionType = "c" },                      // занята
        });

        Assert.Equal(2, accepted);
        var notice = rig.Tools.GetState().Notice!;
        Assert.Contains("«M»", notice);
        Assert.Contains("уже используется", notice);
        var states = rig.Tools.GetState().Hotkeys;
        Assert.True(states.First(h => h.Keys == "Ctrl+K").Registered);
        var busy = states.First(h => h.Keys == "F6");
        Assert.False(busy.Registered);
        Assert.Contains("занято", busy.Error);
    }

    [Fact]
    public void Hotkeys_saved_in_the_config_are_registered_at_startup()
    {
        using var rig = new Rig();
        rig.Cfg.Hotkeys.Add(new HotkeyBinding { Keys = "Ctrl+Alt+K", ActionType = "autoclicker.toggle" });
        rig.Tools.Initialize();
        Assert.Single(rig.Hotkeys.Registered);
    }

    [Fact]
    public void Failed_action_is_reported_in_the_notice()
    {
        using var rig = new Rig();
        rig.Tools.ExecuteAction = (_, _) => Task.FromResult(new ActionResult(false, "нет такого действия"));
        rig.Tools.Initialize();
        rig.Tools.SetHotkeys(new[] { new HotkeyBinding { Keys = "F7", ActionType = "nope" } });
        rig.Hotkeys.Press(1);
        SpinWait.SpinUntil(() => rig.Tools.GetState().Notice is not null, 2000);
        Assert.Contains("нет такого действия", rig.Tools.GetState().Notice);
    }
}
