using System.Diagnostics;
using DeckPanel.Core.Actions;

namespace DeckPanel.Core.Tools;

/// <summary>
/// Инструменты агента: скрипты (AutoHotkey, PowerShell, bat), автокликер и глобальные горячие клавиши.
/// Скрипты и горячие клавиши запускают любое действие DeckPanel, поэтому всё, что можно повесить на кнопку пульта,
/// можно повесить и на сочетание клавиш. Фоновый поток раз в секунду обновляет состояние запущенных скриптов.
/// </summary>
public sealed class ToolsService : IDisposable
{
    public const int MinClickIntervalMs = 10;
    public const int MaxClickIntervalMs = 60_000;
    public const int MaxHotkeys = 50;
    /// <summary>Автокликер выключается сам: забытый включённым, он продолжал бы щёлкать в любой программе.</summary>
    public static readonly TimeSpan MaxClickerRunTime = TimeSpan.FromMinutes(30);
    private static readonly string[] DefaultScriptExtensions = { ".ahk", ".ps1", ".bat", ".cmd", ".exe" };
    private static readonly TimeSpan DetectInterval = TimeSpan.FromSeconds(3);

    private readonly ToolsConfig _cfg;
    private readonly object _sync;
    private readonly Action _persist;
    private readonly Func<IScriptRunner>? _scriptFactory;
    private readonly Func<IMouseClicker>? _clickerFactory;
    private readonly Func<IHotkeyBackend>? _hotkeyFactory;
    private readonly Func<long> _nowMs;

    private IScriptRunner? _scripts;
    private IMouseClicker? _clicker;
    private IHotkeyBackend? _hotkeys;
    private Thread? _thread;
    private volatile bool _stop;

    private readonly Dictionary<string, int> _pids = new();
    private IReadOnlyList<(string Path, int Pid)> _running = Array.Empty<(string, int)>();
    private long _lastDetect = long.MinValue / 2;
    private readonly Dictionary<int, string?> _hotkeyErrors = new(); // по индексу сочетания; null значит зарегистрировано
    private string? _notice;
    private string? _lastKey;

    private CancellationTokenSource? _clickerCts;
    private long _clicks;

    /// <summary>Выполняет действие DeckPanel по типу и параметрам. Назначается при запуске агента.</summary>
    public Func<string, IReadOnlyDictionary<string, string>, Task<ActionResult>>? ExecuteAction { get; set; }

    public event Action<ToolsState>? StateChanged;

    public ToolsService(
        ToolsConfig cfg, object sync, Action persist,
        Func<IScriptRunner>? scriptRunnerFactory = null,
        Func<IMouseClicker>? clickerFactory = null,
        Func<IHotkeyBackend>? hotkeyBackendFactory = null,
        Func<long>? nowMs = null)
    {
        _cfg = cfg;
        _sync = sync;
        _persist = persist;
        _scriptFactory = scriptRunnerFactory;
        _clickerFactory = clickerFactory;
        _hotkeyFactory = hotkeyBackendFactory;
        _nowMs = nowMs ?? (() => Environment.TickCount64);
    }

    // ------------------------------------------------------------------ запуск и остановка

    /// <summary>Создаёт бэкенды, регистрирует горячие клавиши и запускает скрипты с автозапуском.</summary>
    public void Initialize()
    {
        try { _scripts ??= _scriptFactory?.Invoke(); } catch (Exception) { _scripts = null; }
        try { _clicker ??= _clickerFactory?.Invoke(); } catch (Exception) { _clicker = null; }
        try
        {
            if (_hotkeys is null && _hotkeyFactory is not null)
            {
                _hotkeys = _hotkeyFactory();
                _hotkeys.Pressed += OnHotkey;
            }
        }
        catch (Exception) { _hotkeys = null; }

        RegisterHotkeys();
        Step();
        foreach (var entry in _cfg.Scripts.Where(s => s.AutoStart).ToList())
            if (!IsRunning(entry.Id)) StartScript(entry.Id);
    }

    public void Start()
    {
        if (_thread is not null) return;
        Initialize();
        _stop = false;
        _thread = new Thread(() =>
        {
            while (!_stop)
            {
                try { Step(); } catch (Exception) { /* сбой одного прохода не должен останавливать сервис */ }
                Thread.Sleep(1000);
            }
        }) { IsBackground = true, Name = "DeckPanel.Tools" };
        _thread.Start();
    }

    public void Dispose()
    {
        _stop = true;
        StopClicker();
        _thread?.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        try { _hotkeys?.UnregisterAll(); _hotkeys?.Dispose(); } catch (Exception) { }
        _hotkeys = null;
        // Запущенные скрипты остаются работать: это отдельные программы пользователя, а не часть агента
        try { _scripts?.Dispose(); } catch (Exception) { }
        _scripts = null;
    }

    /// <summary>Один проход: обновляет состояние скриптов и сообщает панели об изменениях. Публичный для тестов.</summary>
    public void Step()
    {
        var now = _nowMs();
        if (_scripts is not null && now - _lastDetect >= (long)DetectInterval.TotalMilliseconds)
        {
            _lastDetect = now;
            IReadOnlyList<(string Path, int Pid)> running;
            try { running = _scripts.FindRunning(); } catch (Exception) { running = Array.Empty<(string, int)>(); }
            lock (_sync) _running = running;
        }
        RaiseIfDifferent();
    }

    // ------------------------------------------------------------------ скрипты

    private static string Norm(string path) => path.Trim().Replace('/', '\\').ToLowerInvariant();

    /// <summary>Pid процесса скрипта: запущенный нами или найденный среди работающих (запуск из автозагрузки Windows).</summary>
    private int? PidOf(ScriptEntry entry)
    {
        if (_pids.TryGetValue(entry.Id, out var pid))
        {
            if (_scripts?.IsRunning(pid) == true) return pid;
            _pids.Remove(entry.Id);
        }
        var found = _running.FirstOrDefault(r => Norm(r.Path) == Norm(entry.Path));
        return found.Pid > 0 ? found.Pid : null;
    }

    public bool IsRunning(string id)
    {
        lock (_sync) return _cfg.Scripts.FirstOrDefault(s => s.Id == id) is { } e && PidOf(e) is not null;
    }

    public IReadOnlyList<string> SupportedExtensions => _scripts?.SupportedExtensions ?? DefaultScriptExtensions;

    /// <summary>Добавляет скрипт в список. Возвращает его идентификатор или null (файла нет или тип не поддерживается).</summary>
    public string? AddScript(string path, string? name = null)
    {
        path = (path ?? "").Trim().Trim('"');
        if (!Path.IsPathRooted(path) || !File.Exists(path))
        {
            SetNotice("Файл не найден. Укажите полный путь к скрипту.");
            return null;
        }
        if (!SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            SetNotice($"Тип файла не поддерживается. Можно: {string.Join(", ", SupportedExtensions)}.");
            return null;
        }

        string id;
        lock (_sync)
        {
            var existing = _cfg.Scripts.FirstOrDefault(s => Norm(s.Path) == Norm(path));
            if (existing is not null) return existing.Id;
            var entry = new ScriptEntry
            {
                Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : name!.Trim(),
                Path = path,
            };
            if (_cfg.Scripts.Count >= 100) { SetNotice("Слишком много скриптов."); return null; }
            _cfg.Scripts.Add(entry);
            id = entry.Id;
            _persist();
        }
        Raise();
        return id;
    }

    public bool RemoveScript(string id)
    {
        lock (_sync)
        {
            var removed = _cfg.Scripts.RemoveAll(s => s.Id == id) > 0;
            if (!removed) return false;
            _pids.Remove(id);
            _persist();
        }
        Raise();
        return true;
    }

    public bool SetScriptAutoStart(string id, bool value)
    {
        lock (_sync)
        {
            var entry = _cfg.Scripts.FirstOrDefault(s => s.Id == id);
            if (entry is null) return false;
            entry.AutoStart = value;
            _persist();
        }
        Raise();
        return true;
    }

    public bool StartScript(string id)
    {
        ScriptEntry? entry;
        lock (_sync) entry = _cfg.Scripts.FirstOrDefault(s => s.Id == id);
        if (entry is null) return false;
        if (_scripts is null) { SetNotice("Запуск скриптов недоступен на этом компьютере."); return false; }
        if (IsRunning(id)) return true;
        if (!File.Exists(entry.Path)) { SetNotice($"Файл «{entry.Name}» не найден: {entry.Path}"); return false; }

        var pid = _scripts.Start(entry.Path, entry.Args, out var error);
        if (pid is null)
        {
            SetNotice($"Не удалось запустить «{entry.Name}»: {error}");
            return false;
        }
        lock (_sync) _pids[id] = pid.Value;
        SetNotice(null);
        Raise();
        return true;
    }

    public bool StopScript(string id)
    {
        ScriptEntry? entry;
        int? pid;
        lock (_sync)
        {
            entry = _cfg.Scripts.FirstOrDefault(s => s.Id == id);
            pid = entry is null ? null : PidOf(entry);
        }
        if (entry is null) return false;
        if (pid is null) return true;
        var ok = _scripts?.Stop(pid.Value) ?? false;
        lock (_sync)
        {
            _pids.Remove(id);
            _running = _running.Where(r => r.Pid != pid.Value).ToList();
        }
        if (!ok) SetNotice($"Не удалось остановить «{entry.Name}».");
        Raise();
        return ok;
    }

    public bool ToggleScript(string id) => IsRunning(id) ? StopScript(id) : StartScript(id);

    public bool RestartScript(string id)
    {
        StopScript(id);
        return StartScript(id);
    }

    /// <summary>Находит скрипт по идентификатору или по имени (для действий кнопок пульта).</summary>
    public ScriptEntry? FindScript(string idOrName)
    {
        lock (_sync)
            return _cfg.Scripts.FirstOrDefault(s => s.Id == idOrName)
                ?? _cfg.Scripts.FirstOrDefault(s => string.Equals(s.Name, idOrName, StringComparison.CurrentCultureIgnoreCase));
    }

    public IReadOnlyList<string> ScriptNames()
    {
        lock (_sync) return _cfg.Scripts.Select(s => s.Name).ToList();
    }

    // ------------------------------------------------------------------ автокликер

    public bool ClickerRunning => _clickerCts is not null;

    public bool ConfigureClicker(int intervalMs, string button)
    {
        button = (button ?? "").Trim().ToLowerInvariant();
        if (button is not ("left" or "right" or "middle")) return false;
        lock (_sync)
        {
            _cfg.AutoClicker.IntervalMs = Math.Clamp(intervalMs, MinClickIntervalMs, MaxClickIntervalMs);
            _cfg.AutoClicker.Button = button;
            _persist();
        }
        Raise();
        return true;
    }

    public bool StartClicker()
    {
        if (_clicker is null) { SetNotice("Автокликер недоступен на этом компьютере."); return false; }
        lock (_sync)
        {
            if (_clickerCts is not null) return true;
            var cts = new CancellationTokenSource();
            _clickerCts = cts;
            _clicks = 0;
            var clicker = _clicker;
            // Источник отмены освобождает сам поток щелчков, когда выйдет из цикла: освобождение снаружи ломало ожидание внутри цикла
            var thread = new Thread(() =>
            {
                try { ClickLoop(clicker, cts.Token); }
                finally { try { cts.Dispose(); } catch (ObjectDisposedException) { } }
            }) { IsBackground = true, Name = "DeckPanel.AutoClicker" };
            thread.Start();
        }
        Raise();
        return true;
    }

    public void StopClicker()
    {
        CancellationTokenSource? cts;
        lock (_sync) { cts = _clickerCts; _clickerCts = null; }
        if (cts is null) return;
        try { cts.Cancel(); } catch (ObjectDisposedException) { }
        Raise();
    }

    public bool ToggleClicker()
    {
        if (ClickerRunning) { StopClicker(); return true; }
        return StartClicker();
    }

    private void ClickLoop(IMouseClicker clicker, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var next = TimeSpan.Zero;
        while (!ct.IsCancellationRequested)
        {
            if (watch.Elapsed >= MaxClickerRunTime)
            {
                SetNotice("Автокликер выключился сам через 30 минут работы.");
                StopClicker();
                return;
            }
            int interval;
            string button;
            lock (_sync) { interval = _cfg.AutoClicker.IntervalMs; button = _cfg.AutoClicker.Button; }
            try { clicker.Click(button); }
            catch (Exception) { /* окно с повышенными правами не принимает ввод: пропускаем щелчок */ }
            Interlocked.Increment(ref _clicks);

            next += TimeSpan.FromMilliseconds(interval);
            var wait = next - watch.Elapsed;
            if (wait < TimeSpan.Zero) { next = watch.Elapsed; wait = TimeSpan.Zero; } // отстали: не пытаемся догнать пачкой щелчков
            if (wait > TimeSpan.Zero && ct.WaitHandle.WaitOne(wait)) break;
        }
    }

    // ------------------------------------------------------------------ горячие клавиши

    /// <summary>
    /// Заменяет список горячих клавиш целиком. Некорректные записи отклоняются с пояснением в Notice, остальное применяется.
    /// Возвращает число принятых записей.
    /// </summary>
    public int SetHotkeys(IEnumerable<HotkeyBinding> items)
    {
        var accepted = new List<HotkeyBinding>();
        var seen = new HashSet<(uint, uint)>();
        var problems = new List<string>();

        foreach (var item in items.Take(MaxHotkeys))
        {
            if (string.IsNullOrWhiteSpace(item.ActionType)) { problems.Add($"«{item.Keys}»: не выбрано действие"); continue; }
            if (!HotkeyParser.TryParseRegistration(item.Keys, out var mods, out var vk, out var error)) { problems.Add($"«{item.Keys}»: {error}"); continue; }
            if (!seen.Add((mods, vk))) { problems.Add($"«{item.Keys}»: это сочетание уже используется"); continue; }
            accepted.Add(new HotkeyBinding
            {
                Id = string.IsNullOrEmpty(item.Id) ? Guid.NewGuid().ToString("N") : item.Id,
                Keys = item.Keys.Trim(),
                ActionType = item.ActionType.Trim(),
                Params = new Dictionary<string, string>(item.Params),
            });
        }

        lock (_sync)
        {
            _cfg.Hotkeys = accepted;
            _persist();
        }
        RegisterHotkeys();
        SetNotice(problems.Count == 0 ? null : string.Join("; ", problems));
        Raise();
        return accepted.Count;
    }

    private void RegisterHotkeys()
    {
        List<HotkeyBinding> bindings;
        lock (_sync)
        {
            bindings = _cfg.Hotkeys.ToList();
            _hotkeyErrors.Clear();
        }
        if (_hotkeys is null)
        {
            lock (_sync) for (var i = 0; i < bindings.Count; i++) _hotkeyErrors[i] = "Глобальные горячие клавиши недоступны";
            return;
        }

        try { _hotkeys.UnregisterAll(); } catch (Exception) { }
        for (var i = 0; i < bindings.Count; i++)
        {
            string? err = null;
            if (!HotkeyParser.TryParseRegistration(bindings[i].Keys, out var mods, out var vk, out var parseError)) err = parseError;
            else
            {
                bool ok;
                try { ok = _hotkeys.Register(i + 1, mods | HotkeyParser.ModNoRepeat, vk); } catch (Exception) { ok = false; }
                if (!ok) err = "Сочетание занято другой программой";
            }
            lock (_sync) _hotkeyErrors[i] = err;
        }
    }

    private void OnHotkey(int id)
    {
        HotkeyBinding? binding;
        lock (_sync) binding = id >= 1 && id <= _cfg.Hotkeys.Count ? _cfg.Hotkeys[id - 1] : null;
        var run = ExecuteAction;
        if (binding is null || run is null) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var result = await run(binding.ActionType, binding.Params);
                if (!result.Success) SetNotice($"Сочетание {binding.Keys}: {result.Error ?? "действие не выполнено"}");
            }
            catch (Exception ex) { SetNotice($"Сочетание {binding.Keys}: {ex.Message}"); }
        });
    }

    // ------------------------------------------------------------------ состояние

    public ToolsState GetState()
    {
        lock (_sync)
        {
            var scripts = _cfg.Scripts.Select(s =>
            {
                var pid = PidOf(s);
                return new ScriptState(s.Id, s.Name, s.Path, KindOf(s.Path), pid is not null, pid, s.AutoStart, !File.Exists(s.Path), s.Args);
            }).ToList();

            var known = _cfg.Scripts.Select(s => Norm(s.Path)).ToHashSet();
            var detected = _running
                .Where(r => !known.Contains(Norm(r.Path)))
                .Select(r => new DetectedScript(Path.GetFileNameWithoutExtension(r.Path), r.Path, r.Pid))
                .ToList();

            var hotkeys = _cfg.Hotkeys.Select((h, i) =>
                new HotkeyState(h.Id, h.Keys, h.ActionType, h.Params, _hotkeyErrors.GetValueOrDefault(i) is null, _hotkeyErrors.GetValueOrDefault(i))).ToList();

            return new ToolsState(
                scripts, detected,
                new AutoClickerState(_clickerCts is not null, _cfg.AutoClicker.IntervalMs, _cfg.AutoClicker.Button, Interlocked.Read(ref _clicks)),
                hotkeys, _scripts is not null, _notice);
        }
    }

    private static string KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".ahk" => "AutoHotkey",
        ".ps1" => "PowerShell",
        ".bat" or ".cmd" => "Пакетный файл",
        ".exe" => "Программа",
        _ => "Файл",
    };

    private void SetNotice(string? text)
    {
        lock (_sync) _notice = text;
        RaiseIfDifferent();
    }

    private void Raise()
    {
        var state = GetState();
        lock (_sync) _lastKey = System.Text.Json.JsonSerializer.Serialize(state);
        StateChanged?.Invoke(state);
    }

    private void RaiseIfDifferent()
    {
        var state = GetState();
        var key = System.Text.Json.JsonSerializer.Serialize(state);
        lock (_sync)
        {
            if (key == _lastKey) return;
            _lastKey = key;
        }
        StateChanged?.Invoke(state);
    }
}
