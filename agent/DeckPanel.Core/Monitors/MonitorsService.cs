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

    private IMonitorBackend? _backend;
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

    public event Action<MonitorsState>? StateChanged;

    public MonitorsService(
        MonitorsConfig cfg,
        object sync,
        Action persist,
        Func<IMonitorBackend> backendFactory,
        Func<long>? nowMs = null)
    {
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
            _backend?.Dispose();
            _backend = null;
        }
    }

    /// <summary>Создаёт бэкенд и делает первое чтение. Сбой создания оставляет сервис с пустым списком мониторов.</summary>
    public void Initialize()
    {
        try { _backend ??= _factory(); }
        catch (Exception) { _backend = null; return; }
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
        _backend?.Dispose();
        _backend = null;
    }

    // ------------------------------------------------------------- мутаторы

    /// <summary>Яркость в процентах. false, если монитор неизвестен или не поддерживает регулировку по DDC/CI.</summary>
    public bool SetBrightness(string monitorId, int value) => QueueDdc(monitorId, value, MonitorCapabilities.Brightness);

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
            return new MonitorsState(_monitors.ToList(), profiles, _cfg.ActiveProfileId, _currentTopology, _notice);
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

        RaiseIfDifferent();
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
