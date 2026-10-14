using DeckPanel.Core.Models;
using DeckPanel.Core.Protocol;

namespace DeckPanel.Core.Monitors;

/// <summary>
/// Сервис управления мониторами: DDC/CI яркость, контраст, входы, а также профили и топологии дисплеев (CCD API).
/// Выполняет обращения к оборудованию в отдельном потоке во избежание блокировок WebSocket-сессий из-за задержек I2C/DDC.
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
    private readonly Dictionary<string, int> _pendingBrightness = new();
    private readonly Dictionary<string, int> _pendingContrast = new();
    private readonly Dictionary<string, int> _pendingInput = new();
    private bool _refreshRequested = true;
    private long _lastRefresh = long.MinValue / 2;
    private long _lastActionAt = 0;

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
                Step();
                Thread.Sleep(20);
            }
        }
        finally
        {
            _backend?.Dispose();
            _backend = null;
        }
    }

    public void Initialize()
    {
        _backend ??= _factory();
        RefreshFromBackend();
    }

    /// <summary>
    /// Один шаг цикла обработки. Доступен публично для детерминированного тестирования без потоков.
    /// </summary>
    public void Step()
    {
        if (_backend is null) return;

        var now = _nowMs();
        bool stateChanged = false;

        // 1. Применяем отложенные изменения яркости
        Dictionary<string, int> toApplyBrightness;
        Dictionary<string, int> toApplyContrast;
        Dictionary<string, int> toApplyInput;
        lock (_sync)
        {
            if (now - _lastActionAt < (long)DebounceDelay.TotalMilliseconds &&
                (_pendingBrightness.Count > 0 || _pendingContrast.Count > 0 || _pendingInput.Count > 0))
            {
                return;
            }

            toApplyBrightness = new Dictionary<string, int>(_pendingBrightness);
            _pendingBrightness.Clear();

            toApplyContrast = new Dictionary<string, int>(_pendingContrast);
            _pendingContrast.Clear();

            toApplyInput = new Dictionary<string, int>(_pendingInput);
            _pendingInput.Clear();
        }

        foreach (var (id, val) in toApplyBrightness)
        {
            try { _backend.SetBrightness(id, val); }
            catch { /* игнорируем ошибки отдельных DDC/CI вызовов */ }
        }

        foreach (var (id, val) in toApplyContrast)
        {
            try { _backend.SetContrast(id, val); }
            catch { /* игнорируем ошибки отдельных DDC/CI вызовов */ }
        }

        foreach (var (id, val) in toApplyInput)
        {
            try { _backend.SetInput(id, val); }
            catch { /* игнорируем ошибки отдельных DDC/CI вызовов */ }
        }

        // 2. Периодическое или запрошенное обновление мониторов
        if (_refreshRequested || now - _lastRefresh >= (long)RefreshInterval.TotalMilliseconds)
        {
            _refreshRequested = false;
            _lastRefresh = now;
            if (RefreshFromBackend()) stateChanged = true;
        }

        if (stateChanged)
        {
            var st = GetState();
            StateChanged?.Invoke(st);
        }
    }

    private bool RefreshFromBackend()
    {
        if (_backend is null) return false;

        IReadOnlyList<DisplayMonitor> nextMonitors;
        string? nextTopology;
        try
        {
            nextMonitors = _backend.GetMonitors();
            nextTopology = _backend.GetCurrentTopology();
        }
        catch
        {
            return false;
        }

        lock (_sync)
        {
            _monitors = nextMonitors.ToList();
            _currentTopology = nextTopology;
        }
        return true;
    }

    public MonitorsState GetState()
    {
        lock (_sync)
        {
            var profiles = _cfg.Profiles
                .Select(p => new DisplayProfile(p.Id, p.Name, p.Topology, p.EncodedConfig))
                .ToList();

            return new MonitorsState(
                _monitors.ToList(),
                profiles,
                _cfg.ActiveProfileId,
                _currentTopology);
        }
    }

    public bool SetBrightness(string monitorId, int value)
    {
        value = Math.Clamp(value, 0, 100);
        lock (_sync)
        {
            var idx = _monitors.FindIndex(m => m.Id == monitorId);
            if (idx >= 0)
            {
                var cur = _monitors[idx];
                _monitors[idx] = cur with { Brightness = value };
            }
            _pendingBrightness[monitorId] = value;
            _lastActionAt = _nowMs();
        }

        StateChanged?.Invoke(GetState());
        return true;
    }

    public bool SetContrast(string monitorId, int value)
    {
        value = Math.Clamp(value, 0, 100);
        lock (_sync)
        {
            var idx = _monitors.FindIndex(m => m.Id == monitorId);
            if (idx >= 0)
            {
                var cur = _monitors[idx];
                _monitors[idx] = cur with { Contrast = value };
            }
            _pendingContrast[monitorId] = value;
            _lastActionAt = _nowMs();
        }

        StateChanged?.Invoke(GetState());
        return true;
    }

    public bool SetInput(string monitorId, int inputCode)
    {
        lock (_sync)
        {
            var idx = _monitors.FindIndex(m => m.Id == monitorId);
            if (idx >= 0)
            {
                var cur = _monitors[idx];
                _monitors[idx] = cur with { ActiveInput = inputCode };
            }
            _pendingInput[monitorId] = inputCode;
            _lastActionAt = _nowMs();
        }

        StateChanged?.Invoke(GetState());
        return true;
    }

    public bool SetTopology(string topology)
    {
        if (!DisplayTopologies.IsValid(topology)) return false;

        bool success = false;
        try
        {
            if (_backend is not null) success = _backend.SetTopology(topology);
        }
        catch { return false; }

        if (success)
        {
            lock (_sync)
            {
                _currentTopology = topology;
                _refreshRequested = true;
            }
            StateChanged?.Invoke(GetState());
        }
        return success;
    }

    public bool SaveProfile(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;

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
        catch { /* ignore */ }

        lock (_sync)
        {
            var existing = _cfg.Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.Topology = topology ?? _currentTopology;
                existing.EncodedConfig = encoded;
                _cfg.ActiveProfileId = existing.Id;
            }
            else
            {
                var created = new DisplayProfileConfig
                {
                    Name = name,
                    Topology = topology ?? _currentTopology,
                    EncodedConfig = encoded,
                };
                _cfg.Profiles.Add(created);
                _cfg.ActiveProfileId = created.Id;
            }
            _persist();
        }

        StateChanged?.Invoke(GetState());
        return true;
    }

    public bool ApplyProfile(string profileId)
    {
        DisplayProfileConfig? target;
        lock (_sync)
        {
            target = _cfg.Profiles.FirstOrDefault(p => p.Id == profileId);
        }
        if (target is null) return false;

        bool ok = true;
        if (!string.IsNullOrEmpty(target.EncodedConfig) && _backend is not null)
        {
            try { ok = _backend.ApplyConfig(target.EncodedConfig); }
            catch { ok = false; }
        }
        else if (!string.IsNullOrEmpty(target.Topology) && _backend is not null)
        {
            try { ok = _backend.SetTopology(target.Topology); }
            catch { ok = false; }
        }

        if (ok)
        {
            lock (_sync)
            {
                _cfg.ActiveProfileId = target.Id;
                if (!string.IsNullOrEmpty(target.Topology)) _currentTopology = target.Topology;
                _persist();
                _refreshRequested = true;
            }
            StateChanged?.Invoke(GetState());
        }
        return ok;
    }

    public bool DeleteProfile(string profileId)
    {
        lock (_sync)
        {
            var idx = _cfg.Profiles.FindIndex(p => p.Id == profileId);
            if (idx < 0) return false;

            _cfg.Profiles.RemoveAt(idx);
            if (_cfg.ActiveProfileId == profileId)
                _cfg.ActiveProfileId = null;
            _persist();
        }

        StateChanged?.Invoke(GetState());
        return true;
    }

    public void Dispose()
    {
        _stop = true;
        _thread?.Join(500);
        _backend?.Dispose();
        _backend = null;
    }
}
