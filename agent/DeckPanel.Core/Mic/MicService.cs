using DeckPanel.Core.Models;

namespace DeckPanel.Core.Mic;

/// <summary>
/// Обработка микрофона: хранит настройки, передаёт их движку и сообщает панелям состояние и уровни. Движок создаётся
/// только когда обработка включена, поэтому выключенная функция ничего не открывает в системе.
/// </summary>
public sealed class MicService : IDisposable
{
    private readonly AgentConfig _agent;
    private readonly object _sync;
    private readonly Action _persist;
    private readonly Func<IMicEngine>? _factory;
    private readonly Func<IReadOnlyList<MicInput>>? _inputs;
    private readonly MicTap? _tap;
    private IMicEngine? _engine;
    private bool _engineFailed;
    private MicStatus _status = MicStatus.Off;
    private MicMeters _lastMeters = MicMeters.Silent;
    private Thread? _thread;
    private volatile bool _stop;

    public event Action<MicState>? StateChanged;
    public event Action<MicMeters>? MetersChanged;

    public MicService(AgentConfig agent, object sync, Action persist, Func<IMicEngine>? engineFactory = null, Func<IReadOnlyList<MicInput>>? inputs = null, MicTap? tap = null)
    {
        _inputs = inputs;
        _tap = tap;
        _agent = agent;
        _sync = sync;
        _persist = persist;
        _factory = engineFactory;
    }

    public void Start()
    {
        Apply(raise: false);
        if (_thread is not null) return;
        _stop = false;
        _thread = new Thread(MeterLoop) { IsBackground = true, Name = "DeckPanel.MicMeters" };
        _thread.Start();
    }

    public void Dispose()
    {
        _stop = true;
        _thread?.Join(TimeSpan.FromSeconds(1));
        _thread = null;
        try { _engine?.Dispose(); } catch (Exception) { }
        _engine = null;
    }

    public MicState GetState()
    {
        IReadOnlyList<MicInput>? inputs = null;
        try { inputs = _inputs?.Invoke(); } catch (Exception) { /* список микрофонов недоступен: выбор останется только «по умолчанию» */ }
        lock (_sync) return new MicState(_agent.Mic.Clone(), _status, _engine?.Meters ?? MicMeters.Silent, inputs);
    }

    /// <summary>Заменяет настройки целиком (значения приводятся к допустимым) и применяет их.</summary>
    public void SetConfig(MicConfig incoming)
    {
        var cfg = incoming.Clone();
        cfg.Clamp();
        lock (_sync)
        {
            _agent.Mic = cfg;
            _persist();
        }
        _engineFailed = false; // новая попытка запуска после изменения устройств
        Apply(raise: true);
    }

    public bool ApplyPreset(string name)
    {
        if (!MicPresets.Names.Contains(name)) return false;
        MicConfig current;
        lock (_sync) current = _agent.Mic.Clone();
        SetConfig(MicPresets.Apply(current, name));
        return true;
    }

    public void SetEnabled(bool enabled)
    {
        MicConfig current;
        lock (_sync) current = _agent.Mic.Clone();
        current.Enabled = enabled;
        SetConfig(current);
    }

    private void Apply(bool raise)
    {
        MicConfig cfg;
        lock (_sync) cfg = _agent.Mic.Clone();
        if (_tap is not null) _tap.Level = cfg.Enabled && cfg.ToAudience ? (float)cfg.AudienceLevel : 0f;

        if (cfg.Enabled && _engine is null && !_engineFailed && _factory is not null)
        {
            try
            {
                _engine = _factory();
                _engine.StatusChanged += OnEngineStatus;
            }
            catch (Exception ex)
            {
                _engineFailed = true;
                SetStatus(new MicStatus(true, false, $"Обработка микрофона недоступна: {ex.Message}"));
                return;
            }
        }

        MicStatus status;
        if (_engine is null) status = cfg.Enabled ? (_factory is null ? new MicStatus(true, false, "Обработка микрофона недоступна на этом компьютере") : _status) : MicStatus.Off;
        else
        {
            try { status = _engine.Configure(cfg); }
            catch (Exception ex) { status = new MicStatus(true, false, $"Ошибка обработки микрофона: {ex.Message}"); }
        }

        // выключили: освобождаем микрофон и устройство вывода
        if (!cfg.Enabled && _engine is not null)
        {
            try { _engine.Dispose(); } catch (Exception) { }
            _engine = null;
            status = MicStatus.Off;
        }
        _lastMeters = MicMeters.Silent;
        SetStatus(status, force: raise);
    }

    private void OnEngineStatus(MicStatus status) => SetStatus(status);

    private void SetStatus(MicStatus status, bool force = false)
    {
        lock (_sync)
        {
            if (_status == status && !force) return;
            _status = status;
        }
        StateChanged?.Invoke(GetState());
    }

    private void MeterLoop()
    {
        while (!_stop)
        {
            Thread.Sleep(100);
            var engine = _engine;
            if (engine is null) continue;
            MicMeters m;
            try { m = engine.Meters; } catch (Exception) { continue; }
            if (Math.Abs(m.InputDb - _lastMeters.InputDb) < 0.5 && Math.Abs(m.OutputDb - _lastMeters.OutputDb) < 0.5
                && Math.Abs(m.ReductionDb - _lastMeters.ReductionDb) < 0.3 && m.GateOpen == _lastMeters.GateOpen) continue;
            _lastMeters = m;
            MetersChanged?.Invoke(m);
        }
    }
}
