using DeckPanel.Core.Models;

namespace DeckPanel.Core.Monitors;

/// <summary>
/// Сервис управления мониторами: DDC/CI яркость, контраст, входы, а также профили и топологии дисплеев (CCD API).
///
/// Все обращения к оборудованию выполняет один рабочий поток. Команды, которые могут занять секунды (смена топологии,
/// применение профиля), ставятся в очередь и не блокируют WebSocket-сессию. Результат приходит в состоянии как
/// <see cref="MonitorsNotice"/>.
///
/// DDC/CI не опрашивается постоянно: значения читаются при первом появлении монитора и по явной просьбе
/// (<see cref="RequestRefresh"/>), дальше хранятся в кэше. Периодически проверяется только состав мониторов.
/// </summary>
public sealed class MonitorsService : IDisposable
{
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(40);

    private readonly MonitorsConfig _cfg;
    private readonly object _sync;
    private readonly Action _persist;
    private readonly Func<IMonitorBackend> _factory;
    private readonly Func<long> _nowMs;

    private readonly Func<IScreenBackend>? _screenFactory;
    private IMonitorBackend? _backend;
    private IScreenBackend? _screen;
    private Thread? _thread;
    private volatile bool _stop;

    private List<DisplayMonitor> _monitors = new();
    private string? _currentTopology;
    private MonitorsNotice? _notice;
    private readonly Dictionary<string, int> _pendingBrightness = new();
    private readonly Dictionary<string, int> _pendingContrast = new();
    private readonly Dictionary<string, int> _pendingInput = new();
    private readonly Queue<Action<IMonitorBackend>> _commands = new();
    private bool _refreshRequested = true;
    private bool _readDdcRequested = true;
    private long _lastRefresh = long.MinValue / 2;
    private long _lastActionAt;
    private string? _lastStateKey;

    // Инструменты экрана: затемнение, замок мыши. Хранятся только в памяти: после перезапуска агента экран всегда чистый.
    private readonly Queue<Action<IScreenBackend>> _screenCommands = new();
    private readonly Dictionary<string, int> _dim = new();
    private readonly Dictionary<string, string> _dimDevice = new();
    private readonly Dictionary<string, ScreenRect> _dimApplied = new();
    private bool _suppressPending;                    // замок снят вручную: автозамок не ставится, пока то же приложение остаётся на переднем плане
    private string? _suppressApp;
    private bool _autoLocked;                         // замок поставлен автоматически из-за активного приложения
    private long _lastForegroundCheck = long.MinValue / 2;
    public static readonly TimeSpan ForegroundCheckInterval = TimeSpan.FromMilliseconds(300);
    private readonly Dictionary<string, HashSet<long>> _movedWindows = new();
    private long _lastWindowCheck = long.MinValue / 2;
    public static readonly TimeSpan WindowRecheckInterval = TimeSpan.FromSeconds(2);
    private string? _lockedId;
    private long _lastLockCheck = long.MinValue / 2;
    public static readonly TimeSpan LockRecheckInterval = TimeSpan.FromSeconds(1);

    public event Action<MonitorsState>? StateChanged;

    public MonitorsService(
        MonitorsConfig cfg,
        object sync,
        Action persist,
        Func<IMonitorBackend> backendFactory,
        Func<long>? nowMs = null,
        Func<IScreenBackend>? screenBackendFactory = null)
    {
        _screenFactory = screenBackendFactory;
        _cfg = cfg;
        _sync = sync;
        _persist = persist;
        _factory = backendFactory;
        _nowMs = nowMs ?? (() => Environment.TickCount64);
    }

    // ---------------------------------------------------------------- запуск

    public void Start()
    {
        if (_thread is not null) return;
        _stop = false;
        _thread = new Thread(Run) { IsBackground = true, Name = "DeckPanel.Monitors" };
        _thread.Start();
    }

    private void Run()
    {
        try
        {
            Initialize();
            while (!_stop)
            {
                try { Step(); }
                catch (Exception) { /* сбой одного прохода не должен останавливать сервис и ронять процесс */ }
                Thread.Sleep(20);
            }
        }
        finally
        {
            ReleaseScreen();
            _backend?.Dispose();
            _backend = null;
        }
    }

    /// <summary>Снимает затемнение и замок мыши и освобождает бэкенд экрана: после выхода агента экран не должен остаться чёрным.</summary>
    private void ReleaseScreen()
    {
        var screen = _screen;
        _screen = null;
        if (screen is null) return;
        try { screen.ClipCursor(null); } catch (Exception) { }
        try { screen.ClearDim(); } catch (Exception) { }
        try { screen.Dispose(); } catch (Exception) { }
    }

    /// <summary>Создаёт бэкенд и делает первое чтение. Сбой создания оставляет сервис с пустым списком мониторов.</summary>
    public void Initialize()
    {
        try { _backend ??= _factory(); }
        catch (Exception) { _backend = null; return; }
        try { _screen ??= _screenFactory?.Invoke(); }
        catch (Exception) { _screen = null; }
        Step();
    }

    public void Dispose()
    {
        _stop = true;
        var thread = _thread;
        _thread = null;
        if (thread is not null)
        {
            thread.Join(TimeSpan.FromSeconds(3)); // бэкенд освободит рабочий поток
            return;
        }
        ReleaseScreen();
        _backend?.Dispose();
        _backend = null;
    }

    // ------------------------------------------------------------- мутаторы

    /// <summary>Монитор с известной геометрией или null: команды экрана принимаются только для мониторов, которые сейчас видны.</summary>
    private DisplayMonitor? ScreenTarget(string monitorId)
    {
        var m = _monitors.FirstOrDefault(x => x.Id == monitorId);
        return m is { Device: not null, Width: > 0, Height: > 0 } ? m : null;
    }

    private static ScreenRect AreaOf(DisplayMonitor m) => new(m.X, m.Y, m.Width, m.Height);

    /// <summary>
    /// Привязывает приложение к монитору: его окна переносятся туда сразу и при каждом появлении новых окон.
    /// null убирает привязку (окна остаются где есть). false, если монитор неизвестен или имя пустое.
    /// </summary>
    public bool SetAppMonitor(string process, string? monitorId)
    {
        var key = (process ?? "").Trim().ToLowerInvariant();
        if (key.EndsWith(".exe", StringComparison.Ordinal)) key = key[..^4];
        if (key.Length == 0) return false;
        lock (_sync)
        {
            if (monitorId is null)
            {
                _cfg.AppMonitors.Remove(key);
                _movedWindows.Remove(key);
            }
            else
            {
                if (ScreenTarget(monitorId) is null) return false;
                _cfg.AppMonitors[key] = monitorId;
                _movedWindows[key] = new HashSet<long>(); // окна, которые уже были, переносятся заново
                _lastWindowCheck = long.MinValue / 2;
            }
            _persist();
        }
        Raise();
        return true;
    }

    /// <summary>
    /// Запирать ли мышь на мониторе приложения, пока оно активно. Монитор берётся из привязки приложения, а без привязки
    /// тот, на котором находится его окно. Замок снимается, когда активным становится другое окно.
    /// </summary>
    public bool SetAppMouseLock(string process, bool enabled)
    {
        var key = (process ?? "").Trim().ToLowerInvariant();
        if (key.EndsWith(".exe", StringComparison.Ordinal)) key = key[..^4];
        if (key.Length == 0) return false;
        lock (_sync)
        {
            var has = _cfg.AppMouseLock.Contains(key);
            if (enabled && !has) _cfg.AppMouseLock.Add(key);
            else if (!enabled && has) _cfg.AppMouseLock.Remove(key);
            _lastForegroundCheck = long.MinValue / 2;
            _persist();
        }
        Raise();
        return true;
    }

    /// <summary>Переносит курсор в центр монитора. false, если монитор неизвестен.</summary>
    public bool MoveCursorTo(string monitorId)
    {
        ScreenRect area;
        lock (_sync)
        {
            if (ScreenTarget(monitorId) is not { } m) return false;
            area = AreaOf(m);
            _screenCommands.Enqueue(screen => screen.MoveCursor(area.CenterX, area.CenterY));
        }
        return true;
    }

    /// <summary>Запирает мышь внутри монитора; null снимает замок. false, если монитор неизвестен.</summary>
    public bool LockCursor(string? monitorId)
    {
        lock (_sync)
        {
            if (monitorId is null)
            {
                _lockedId = null;
                _autoLocked = false;
                _suppressPending = _cfg.AppMouseLock.Count > 0;
                _screenCommands.Enqueue(screen => screen.ClipCursor(null));
            }
            else
            {
                if (ScreenTarget(monitorId) is not { } m) return false;
                var area = AreaOf(m);
                _lockedId = monitorId;
                _lastLockCheck = long.MinValue / 2;
                _screenCommands.Enqueue(screen => screen.ClipCursor(area));
            }
        }
        Raise();
        return true;
    }

    /// <summary>
    /// Запирает мышь на мониторе, где сейчас находится активное окно. Если мышь уже заперта, снимает замок.
    /// Определение монитора идёт в потоке экрана, поэтому итог виден в состоянии чуть позже.
    /// </summary>
    public void ToggleLockActiveMonitor()
    {
        lock (_sync)
        {
            if (_lockedId is not null)
            {
                _lockedId = null;
                _autoLocked = false;
                _suppressPending = _cfg.AppMouseLock.Count > 0;
                _screenCommands.Enqueue(screen => screen.ClipCursor(null));
            }
            else
            {
                _screenCommands.Enqueue(screen =>
                {
                    var window = screen.GetForegroundWindowArea();
                    DisplayMonitor? target;
                    lock (_sync) target = _monitors.FirstOrDefault(m => m.Width > 0 && window is not null && AreaOf(m) == window);
                    if (target is null)
                    {
                        SetNotice(false, "Не удалось определить монитор активного окна.");
                        return;
                    }
                    lock (_sync) { _lockedId = target.Id; _lastLockCheck = long.MinValue / 2; }
                    screen.ClipCursor(AreaOf(target));
                });
            }
        }
        Raise();
    }

    /// <summary>Затемнение монитора 0..100 (100 это чёрный экран, 0 снимает слой). false, если монитор неизвестен.</summary>
    public bool SetDim(string monitorId, int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        lock (_sync)
        {
            if (ScreenTarget(monitorId) is not { } m) return false;
            var area = AreaOf(m);
            var device = m.Device!;
            if (percent == 0)
            {
                _dim.Remove(monitorId);
                _dimDevice.Remove(monitorId);
                _dimApplied.Remove(monitorId);
            }
            else
            {
                _dim[monitorId] = percent;
                _dimDevice[monitorId] = device;
                _dimApplied[monitorId] = area;
            }
            _screenCommands.Enqueue(screen => screen.SetDim(device, area, percent));
        }
        Raise();
        return true;
    }

    /// <summary>Делает монитор основным. Итог придёт в Notice.</summary>
    public bool SetPrimary(string monitorId)
    {
        lock (_sync)
        {
            if (ScreenTarget(monitorId) is not { } m) return false;
            if (m.IsPrimary) return true;
            var device = m.Device!;
            var name = m.Name;
            _screenCommands.Enqueue(screen => ExecuteSetPrimary(screen, device, name));
        }
        return true;
    }

    /// <summary>Снимает затемнение со всех мониторов и замок мыши. Нужно, если экран остался чёрным.</summary>
    public void ReleaseScreenTools()
    {
        lock (_sync)
        {
            _dim.Clear();
            _dimDevice.Clear();
            _dimApplied.Clear();
            _lockedId = null;
            _autoLocked = false;
            _suppressPending = _cfg.AppMouseLock.Count > 0;
            _screenCommands.Enqueue(screen => { screen.ClipCursor(null); screen.ClearDim(); });
        }
        Raise();
    }

    /// <summary>Яркость в процентах. false, если монитор неизвестен или не поддерживает регулировку по DDC/CI.</summary>
    public bool SetBrightness(string monitorId, int value)
    {
        value = Math.Clamp(value, 0, 100);
        // «Связать яркость»: остальные мониторы сдвигаются на столько же, на сколько сдвинули этот, поэтому разница между ними сохраняется
        // (у телевизора может быть 30%, у монитора 60%: ползунок двигает обоих вместе, а не выравнивает)
        int delta = 0;
        List<(string Id, int Value)> others = new();
        lock (_sync)
        {
            var current = _monitors.FirstOrDefault(m => m.Id == monitorId);
            if (_cfg.LinkBrightness && current?.Brightness is { } before)
            {
                delta = value - before;
                others = _monitors.Where(m => m.Id != monitorId && m.Brightness is not null && m.SupportedCapabilities.Contains(MonitorCapabilities.Brightness))
                    .Select(m => (m.Id, Math.Clamp(m.Brightness!.Value + delta, 0, 100))).ToList();
            }
        }
        if (!QueueDdc(monitorId, value, MonitorCapabilities.Brightness)) return false;
        foreach (var (id, v) in others) QueueDdc(id, v, MonitorCapabilities.Brightness);
        return true;
    }

    /// <summary>Выравнивает яркость всех мониторов по основному (или по первому, если основной не поддерживает регулировку). Возвращает значение или null.</summary>
    public int? MatchBrightness()
    {
        int? level;
        List<string> ids;
        lock (_sync)
        {
            var capable = _monitors.Where(m => m.Brightness is not null && m.SupportedCapabilities.Contains(MonitorCapabilities.Brightness)).ToList();
            level = (capable.FirstOrDefault(m => m.IsPrimary) ?? capable.FirstOrDefault())?.Brightness;
            ids = capable.Select(m => m.Id).ToList();
        }
        if (level is null) return null;
        foreach (var id in ids) QueueDdc(id, level.Value, MonitorCapabilities.Brightness);
        return level;
    }

    /// <summary>Показывает номера мониторов (как в списке панели) на самих экранах на пару секунд. Возвращает число мониторов.</summary>
    public int IdentifyMonitors(int milliseconds = 2500)
    {
        List<(int Number, ScreenRect Area)> items;
        lock (_sync)
        {
            items = _monitors.Where(m => m.Width > 0).Select((m, i) => (i + 1, AreaOf(m))).ToList();
            if (items.Count > 0) _screenCommands.Enqueue(screen => screen.Identify(items, milliseconds));
        }
        return items.Count;
    }

    public void SetLinkBrightness(bool enabled)
    {
        lock (_sync) { if (_cfg.LinkBrightness == enabled) return; _cfg.LinkBrightness = enabled; _persist(); }
        Raise();
    }

    /// <summary>Сдвигает яркость на delta процентов. target: all, primary, secondary (все, кроме основного). Возвращает новую яркость или null.</summary>
    public int? AdjustBrightness(int delta, string target = "all")
    {
        List<(string Id, int Value)> work;
        lock (_sync)
        {
            work = _monitors
                .Where(m => m.SupportedCapabilities.Contains(MonitorCapabilities.Brightness) && m.Brightness is not null)
                .Where(m => target switch { "primary" => m.IsPrimary, "secondary" => !m.IsPrimary, _ => true })
                .Select(m => (m.Id, Math.Clamp(m.Brightness!.Value + delta, 0, 100))).ToList();
        }
        if (work.Count == 0) return null;
        foreach (var (id, value) in work) QueueDdc(id, value, MonitorCapabilities.Brightness);
        return work[0].Value;
    }

    /// <summary>Задаёт яркость или контраст всем подходящим мониторам (target: all, primary, secondary). Возвращает число затронутых мониторов.</summary>
    public int SetImage(string capability, int value, string target = "all")
    {
        List<string> ids;
        lock (_sync)
        {
            ids = _monitors.Where(m => m.SupportedCapabilities.Contains(capability))
                .Where(m => target switch { "primary" => m.IsPrimary, "secondary" => !m.IsPrimary, _ => true }).Select(m => m.Id).ToList();
        }
        foreach (var id in ids) QueueDdc(id, value, capability);
        return ids.Count;
    }

    // ----- пресеты изображения -----

    public bool SaveImagePreset(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) return false;
        if (name.Length > 40) name = name[..40];
        lock (_sync)
        {
            var settings = new Dictionary<string, MonitorImageConfig>();
            foreach (var m in _monitors.Where(m => m.Brightness is not null || m.Contrast is not null || m.ActiveInput is not null))
                settings[m.Id] = new MonitorImageConfig { Brightness = m.Brightness, Contrast = m.Contrast, Input = m.ActiveInput };
            if (settings.Count == 0) return false;
            var existing = _cfg.ImagePresets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (existing is not null) existing.Monitors = settings;
            else _cfg.ImagePresets.Add(new ImagePresetConfig { Name = name, Monitors = settings });
            _persist();
        }
        Raise();
        return true;
    }

    /// <summary>Применяет пресет по идентификатору или названию (достаточно части названия). Возвращает название применённого пресета или null.</summary>
    public string? ApplyImagePreset(string idOrName)
    {
        ImagePresetConfig? preset;
        lock (_sync)
        {
            var key = (idOrName ?? "").Trim();
            preset = _cfg.ImagePresets.FirstOrDefault(p => p.Id == key)
                ?? _cfg.ImagePresets.FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.CurrentCultureIgnoreCase))
                ?? _cfg.ImagePresets.FirstOrDefault(p => key.Length > 1 && p.Name.Contains(key, StringComparison.CurrentCultureIgnoreCase));
        }
        if (preset is null) return null;
        foreach (var (id, s) in preset.Monitors)
        {
            if (s.Brightness is { } b) QueueDdc(id, b, MonitorCapabilities.Brightness);
            if (s.Contrast is { } c) QueueDdc(id, c, MonitorCapabilities.Contrast);
            if (s.Input is { } i) SetInput(id, i);
        }
        return preset.Name;
    }

    public bool DeleteImagePreset(string id)
    {
        lock (_sync)
        {
            if (_cfg.ImagePresets.RemoveAll(p => p.Id == id) == 0) return false;
            _persist();
        }
        Raise();
        return true;
    }

    public bool SetContrast(string monitorId, int value) => QueueDdc(monitorId, value, MonitorCapabilities.Contrast);

    private bool QueueDdc(string monitorId, int value, string capability)
    {
        value = Math.Clamp(value, 0, 100);
        lock (_sync)
        {
            var idx = _monitors.FindIndex(m => m.Id == monitorId);
            if (idx < 0 || !_monitors[idx].SupportedCapabilities.Contains(capability)) return false;

            var cur = _monitors[idx];
            _monitors[idx] = capability == MonitorCapabilities.Brightness ? cur with { Brightness = value } : cur with { Contrast = value };
            (capability == MonitorCapabilities.Brightness ? _pendingBrightness : _pendingContrast)[monitorId] = value;
            _lastActionAt = _nowMs();
        }
        Raise();
        return true;
    }

    /// <summary>
    /// Переключает вход. Принимаются только коды из списка входов монитора: произвольный код может оставить экран без сигнала.
    /// </summary>
    public bool SetInput(string monitorId, int inputCode)
    {
        lock (_sync)
        {
            var idx = _monitors.FindIndex(m => m.Id == monitorId);
            if (idx < 0) return false;
            var m = _monitors[idx];
            if (!m.SupportedCapabilities.Contains(MonitorCapabilities.Input) || m.Inputs.All(i => i.Code != inputCode)) return false;

            _monitors[idx] = m with { ActiveInput = inputCode };
            _pendingInput[monitorId] = inputCode;
            _lastActionAt = _nowMs();
        }
        Raise();
        return true;
    }

    /// <summary>Ставит смену топологии в очередь. false, если такой топологии нет. Итог придёт в Notice.</summary>
    public bool SetTopology(string topology)
    {
        if (!DisplayTopologies.IsValid(topology)) return false;
        lock (_sync) _commands.Enqueue(backend => ExecuteSetTopology(backend, topology));
        return true;
    }

    public bool SaveProfile(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) return false;
        if (name.Length > 40) name = name[..40];

        string? encoded = null;
        string? topology = null;
        try
        {
            if (_backend is not null)
            {
                encoded = _backend.CaptureCurrentConfig();
                topology = _backend.GetCurrentTopology();
            }
        }
        catch (Exception) { /* профиль сохранится без снимка конфигурации, только с топологией */ }

        lock (_sync)
        {
            var existing = _cfg.Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (existing is not null)
            {
                existing.Topology = topology ?? _currentTopology;
                existing.EncodedConfig = encoded;
                _cfg.ActiveProfileId = existing.Id;
            }
            else
            {
                var created = new DisplayProfileConfig { Name = name, Topology = topology ?? _currentTopology, EncodedConfig = encoded };
                _cfg.Profiles.Add(created);
                _cfg.ActiveProfileId = created.Id;
            }
            _persist();
        }
        Raise();
        return true;
    }

    /// <summary>Ставит применение профиля в очередь. false, если профиля нет. Итог придёт в Notice.</summary>
    public bool ApplyProfile(string profileId)
    {
        DisplayProfileConfig snapshot;
        lock (_sync)
        {
            var target = _cfg.Profiles.FirstOrDefault(p => p.Id == profileId);
            if (target is null) return false;
            snapshot = new DisplayProfileConfig { Id = target.Id, Name = target.Name, Topology = target.Topology, EncodedConfig = target.EncodedConfig };
            _commands.Enqueue(backend => ExecuteApplyProfile(backend, snapshot));
        }
        return true;
    }

    public bool DeleteProfile(string profileId)
    {
        lock (_sync)
        {
            var idx = _cfg.Profiles.FindIndex(p => p.Id == profileId);
            if (idx < 0) return false;
            _cfg.Profiles.RemoveAt(idx);
            if (_cfg.ActiveProfileId == profileId) _cfg.ActiveProfileId = null;
            _persist();
        }
        Raise();
        return true;
    }

    /// <summary>Перечитать мониторы. С readDdc = true заново читаются яркость, контраст и входы (медленно).</summary>
    public void RequestRefresh(bool readDdc = true)
    {
        lock (_sync)
        {
            _refreshRequested = true;
            _readDdcRequested |= readDdc;
        }
    }

    // ------------------------------------------------------------- состояние

    public MonitorsState GetState()
    {
        lock (_sync)
        {
            var profiles = _cfg.Profiles.Select(p => new DisplayProfile(p.Id, p.Name, p.Topology, p.EncodedConfig)).ToList();
            var monitors = _monitors.Select(m => m with { Dim = _dim.GetValueOrDefault(m.Id), CursorLocked = m.Id == _lockedId }).ToList();
            return new MonitorsState(monitors, profiles, _cfg.ActiveProfileId, _currentTopology, _notice,
                new Dictionary<string, string>(_cfg.AppMonitors), _cfg.AppMouseLock.ToList(),
                _cfg.ImagePresets.Select(p => new ImagePreset(p.Id, p.Name)).ToList(), _cfg.LinkBrightness);
        }
    }

    // ------------------------------------------------------------ цикл работы

    /// <summary>Один шаг цикла. Публичный для детерминированного тестирования без потоков. Вызывать только из рабочего потока.</summary>
    public void Step()
    {
        var backend = _backend;
        if (backend is null) return;
        var now = _nowMs();

        // 1. долгие команды: смена топологии, применение профиля
        while (true)
        {
            Action<IMonitorBackend>? command;
            lock (_sync) command = _commands.Count > 0 ? _commands.Dequeue() : null;
            if (command is null) break;
            try { command(backend); }
            catch (Exception ex) { SetNotice(false, $"Не удалось выполнить команду: {ex.Message}"); }
        }

        // 1б. инструменты экрана: курсор, замок мыши, затемнение, основной монитор
        RunScreenCommands();

        // 2. отложенные записи DDC. Пока пользователь двигает слайдер, ждём паузу и пишем только последнее значение.
        Dictionary<string, int> brightness, contrast, input;
        lock (_sync)
        {
            var settling = now - _lastActionAt < (long)DebounceDelay.TotalMilliseconds;
            if (settling)
            {
                brightness = contrast = input = new Dictionary<string, int>();
            }
            else
            {
                brightness = new Dictionary<string, int>(_pendingBrightness); _pendingBrightness.Clear();
                contrast = new Dictionary<string, int>(_pendingContrast); _pendingContrast.Clear();
                input = new Dictionary<string, int>(_pendingInput); _pendingInput.Clear();
            }
        }
        foreach (var (id, v) in brightness) Try(() => backend.SetBrightness(id, v));
        foreach (var (id, v) in contrast) Try(() => backend.SetContrast(id, v));
        foreach (var (id, v) in input) Try(() => backend.SetInput(id, v));

        // 3. состав мониторов: дёшево раз в RefreshInterval, DDC только по необходимости
        bool refresh;
        lock (_sync) refresh = _refreshRequested || now - _lastRefresh >= (long)RefreshInterval.TotalMilliseconds;
        if (refresh) RefreshMonitors(backend, now);
        KeepScreenTools(now);

        RaiseIfDifferent();
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception) { /* экран не ответил: проверка повторится в следующем проходе */ }
    }

    private static void Try(Func<bool> action)
    {
        try { action(); }
        catch (Exception) { /* монитор не ответил: значение в кэше останется, расхождение видно после обновления */ }
    }

    private void RefreshMonitors(IMonitorBackend backend, long now)
    {
        bool readDdc;
        lock (_sync) readDdc = _readDdcRequested;

        IReadOnlyList<DisplayMonitor> next;
        string? topology;
        try
        {
            next = backend.GetMonitors(readDdc);
            topology = backend.GetCurrentTopology();

            if (!readDdc)
            {
                // дешёвое чтение без DDC: у известных мониторов оставляем кэш, для новых читаем DDC один раз
                List<DisplayMonitor> known;
                lock (_sync) known = _monitors.ToList();
                if (next.Any(m => known.All(k => k.Id != m.Id)))
                {
                    next = backend.GetMonitors(true);
                }
                else
                {
                    next = next.Select(m =>
                    {
                        var prev = known.First(k => k.Id == m.Id);
                        return m with
                        {
                            Brightness = prev.Brightness,
                            Contrast = prev.Contrast,
                            SupportedCapabilities = prev.SupportedCapabilities,
                            Inputs = prev.Inputs,
                            ActiveInput = prev.ActiveInput,
                        };
                    }).ToList();
                }
            }
        }
        catch (Exception)
        {
            lock (_sync) { _refreshRequested = false; _lastRefresh = now; }
            return; // оставляем прежний список: временный сбой не должен очищать экран панели
        }

        lock (_sync)
        {
            _monitors = next.ToList();
            _currentTopology = topology;
            _refreshRequested = false;
            _readDdcRequested = false;
            _lastRefresh = now;
        }
    }

    // ---------------------------------------------------- долгие команды (рабочий поток)

    private void RunScreenCommands()
    {
        var screen = _screen;
        while (true)
        {
            Action<IScreenBackend>? command;
            lock (_sync) command = _screenCommands.Count > 0 ? _screenCommands.Dequeue() : null;
            if (command is null) break;
            if (screen is null)
            {
                SetNotice(false, "Инструменты экрана недоступны на этом компьютере.");
                continue;
            }
            try { command(screen); }
            catch (Exception ex) { SetNotice(false, $"Не удалось выполнить команду экрана: {ex.Message}"); }
        }
    }

    /// <summary>
    /// Держит замок мыши и затемнение в порядке: игры и другие программы снимают замок сами, а раскладка мониторов может
    /// измениться (разрешение, основной монитор, отключение). Затемнение отключённого монитора убирается, замок снимается.
    /// </summary>
    private void KeepScreenTools(long now)
    {
        var screen = _screen;
        if (screen is null) return;

        string? lockedId;
        List<DisplayMonitor> monitors;
        List<(string Id, string Device, int Percent, ScreenRect? Applied)> dims;
        lock (_sync)
        {
            lockedId = _lockedId;
            monitors = _monitors.ToList();
            dims = _dim.Select(kv => (kv.Key, _dimDevice[kv.Key], kv.Value, _dimApplied.GetValueOrDefault(kv.Key))).ToList();
        }

        if (lockedId is not null && now - _lastLockCheck >= (long)LockRecheckInterval.TotalMilliseconds)
        {
            _lastLockCheck = now;
            var m = monitors.FirstOrDefault(x => x.Id == lockedId && x.Width > 0 && x.Height > 0);
            if (m is null)
            {
                lock (_sync) _lockedId = null;
                Try(() => screen.ClipCursor(null));
                SetNotice(false, "Монитор с запертой мышью отключён, замок снят.");
            }
            else
            {
                var want = AreaOf(m);
                if (!Equals(screen.GetClip(), want)) Try(() => screen.ClipCursor(want));
            }
        }

        KeepAppWindows(screen, monitors, now);
        KeepAppMouseLock(screen, monitors, now);

        foreach (var (id, device, percent, applied) in dims)
        {
            var m = monitors.FirstOrDefault(x => x.Id == id && x.Width > 0 && x.Height > 0);
            if (m is null)
            {
                lock (_sync) { _dim.Remove(id); _dimDevice.Remove(id); _dimApplied.Remove(id); }
                Try(() => screen.SetDim(device, new ScreenRect(0, 0, 1, 1), 0));
                continue;
            }
            var area = AreaOf(m);
            if (applied != area)
            {
                lock (_sync) _dimApplied[id] = area;
                Try(() => screen.SetDim(m.Device ?? device, area, percent));
            }
        }
    }

    /// <summary>Переносит окна приложений на привязанные мониторы. Каждое окно переносится один раз: дальше пользователь волен двигать его сам.</summary>
    private void KeepAppWindows(IScreenBackend screen, List<DisplayMonitor> monitors, long now)
    {
        List<(string App, string MonitorId, HashSet<long> Moved)> bindings;
        lock (_sync)
        {
            if (_cfg.AppMonitors.Count == 0 || now - _lastWindowCheck < (long)WindowRecheckInterval.TotalMilliseconds) return;
            _lastWindowCheck = now;
            bindings = _cfg.AppMonitors.Select(kv =>
            {
                if (!_movedWindows.TryGetValue(kv.Key, out var moved)) _movedWindows[kv.Key] = moved = new HashSet<long>();
                return (kv.Key, kv.Value, moved);
            }).ToList();
        }

        foreach (var (app, monitorId, moved) in bindings)
        {
            var m = monitors.FirstOrDefault(x => x.Id == monitorId && x.Width > 0 && x.Height > 0);
            if (m is null) continue; // монитор отключён: окна остаются где есть, привязка сохраняется
            Try(() => screen.MoveAppWindows(app, AreaOf(m), moved));
            if (moved.Count > 500) moved.Clear();
        }
    }

    /// <summary>Автоматический замок мыши: пока на переднем плане приложение из списка, мышь заперта на его мониторе.</summary>
    private void KeepAppMouseLock(IScreenBackend screen, List<DisplayMonitor> monitors, long now)
    {
        List<string> apps;
        Dictionary<string, string> bindings;
        lock (_sync)
        {
            if (_cfg.AppMouseLock.Count == 0 && !_autoLocked) return;
            if (now - _lastForegroundCheck < (long)ForegroundCheckInterval.TotalMilliseconds) return;
            _lastForegroundCheck = now;
            apps = _cfg.AppMouseLock.ToList();
            bindings = new Dictionary<string, string>(_cfg.AppMonitors);
        }

        string? foreground = null;
        ScreenRect? where = null;
        try { foreground = screen.GetForegroundProcess(); where = screen.GetForegroundWindowArea(); }
        catch (Exception) { /* окно переднего плана недоступно (рабочий стол заблокирован): считаем, что активного приложения нет */ }

        // ручное снятие замка сильнее автозамка: до смены приложения на переднем плане замок не возвращается
        bool suppressed;
        lock (_sync)
        {
            if (_suppressPending) { _suppressApp = foreground; _suppressPending = false; }
            if (_suppressApp is not null && _suppressApp != foreground) _suppressApp = null;
            suppressed = _suppressApp is not null;
        }

        var active = !suppressed && foreground is not null && apps.Contains(foreground);
        if (active)
        {
            ScreenRect? target = null;
            if (bindings.TryGetValue(foreground!, out var monitorId) && monitors.FirstOrDefault(m => m.Id == monitorId && m.Width > 0) is { } bound)
                target = AreaOf(bound);
            else if (where is not null)
                target = where;
            if (target is null) return;

            string? lockedMonitor = monitors.FirstOrDefault(m => m.Width > 0 && AreaOf(m) == target)?.Id;
            lock (_sync) { _lockedId = lockedMonitor; _autoLocked = true; }
            if (!Equals(screen.GetClip(), target)) Try(() => screen.ClipCursor(target));
            return;
        }

        if (_autoLocked)
        {
            lock (_sync) { _autoLocked = false; _lockedId = null; }
            Try(() => screen.ClipCursor(null));
        }
    }

    private void ExecuteSetPrimary(IScreenBackend screen, string device, string name)
    {
        bool ok;
        try { ok = screen.SetPrimary(device); }
        catch (Exception) { ok = false; }

        if (!ok)
        {
            SetNotice(false, $"Windows не смогла сделать «{name}» основным монитором.");
            return;
        }
        RequestRefresh(readDdc: false);
        SetNotice(true, $"Основной монитор: {name}.");
    }

    private void ExecuteSetTopology(IMonitorBackend backend, string topology)
    {
        var title = DisplayTopologies.Describe(topology);
        bool ok;
        try { ok = backend.SetTopology(topology); }
        catch (Exception) { ok = false; }

        if (!ok)
        {
            SetNotice(false, $"Windows не смогла переключить режим «{title}». Возможно, не подключены нужные экраны.");
            return;
        }
        lock (_sync) { _currentTopology = topology; _cfg.ActiveProfileId = null; }
        RequestRefresh(readDdc: false);
        SetNotice(true, $"Режим экранов: {title}.");
    }

    private void ExecuteApplyProfile(IMonitorBackend backend, DisplayProfileConfig profile)
    {
        var hasConfig = !string.IsNullOrEmpty(profile.EncodedConfig);
        var hasTopology = DisplayTopologies.IsValid(profile.Topology);

        if (!hasConfig && !hasTopology)
        {
            SetNotice(false, $"В профиле «{profile.Name}» нет данных о раскладке. Сохраните профиль заново.");
            return;
        }

        string? message = null;
        var applied = false;

        if (hasConfig)
        {
            bool valid;
            try { valid = backend.ValidateConfig(profile.EncodedConfig!); }
            catch (Exception) { valid = false; }

            if (valid)
            {
                try { applied = backend.ApplyConfig(profile.EncodedConfig!); }
                catch (Exception) { applied = false; }
                if (!applied) message = $"Windows не применила раскладку профиля «{profile.Name}».";
            }
            else
            {
                // обычная причина: после перезагрузки или смены видеокарты идентификаторы адаптеров в снимке устарели
                message = $"Сохранённая раскладка профиля «{profile.Name}» больше не подходит (изменились подключённые экраны или видеокарта).";
            }
        }

        if (!applied && hasTopology)
        {
            try { applied = backend.SetTopology(profile.Topology!); }
            catch (Exception) { applied = false; }
            if (applied)
                message = $"{message ?? $"Профиль «{profile.Name}»:"} Применён только режим «{DisplayTopologies.Describe(profile.Topology!)}», остальное не восстановлено. Сохраните профиль заново.";
        }

        if (!applied)
        {
            SetNotice(false, message ?? $"Не удалось применить профиль «{profile.Name}».");
            return;
        }

        lock (_sync)
        {
            if (hasTopology) _currentTopology = profile.Topology;
            _cfg.ActiveProfileId = profile.Id;
            _persist();
        }
        RequestRefresh(readDdc: false);
        // полное применение без оговорок это успех, а применение с запасным вариантом остаётся предупреждением
        var full = message is null;
        SetNotice(full, full ? $"Профиль «{profile.Name}» применён." : message!);
    }

    private void SetNotice(bool ok, string text)
    {
        lock (_sync) _notice = new MonitorsNotice(ok, text, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        RaiseIfDifferent();
    }

    // ---------------------------------------------------------------- события

    private void Raise()
    {
        var state = GetState();
        lock (_sync) _lastStateKey = StateKey(state);
        StateChanged?.Invoke(state);
    }

    private void RaiseIfDifferent()
    {
        var state = GetState();
        lock (_sync)
        {
            var key = StateKey(state);
            if (key == _lastStateKey) return;
            _lastStateKey = key;
        }
        StateChanged?.Invoke(state);
    }

    private static string StateKey(MonitorsState s) => System.Text.Json.JsonSerializer.Serialize(s);
}
