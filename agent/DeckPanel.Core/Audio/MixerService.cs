using System.Text.Json;
using DeckPanel.Core.Models;
using DeckPanel.Core.Protocol;

namespace DeckPanel.Core.Audio;

/// <summary>
/// Микшер: превращает действия панели (громкость канала, mute, привязка приложений) в вызовы звукового бэкенда
/// и собирает состояние и уровни для панели.
///
/// Потоки. Любые методы-мутаторы можно вызывать из любого потока: они меняют модель под замком и ставят флаги.
/// Все обращения к бэкенду выполняет только <see cref="Step"/>, который работает в потоке микшера. Так COM-объекты
/// остаются в одном апартаменте.
///
/// Безопасность громкости. Канал начинает управлять приложениями только после первого действия пользователя
/// (<see cref="ChannelLevel.Engaged"/>). До этого приложения сохраняют свою громкость, а канал показывает её как есть.
/// </summary>
public sealed class MixerService : IDisposable
{
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan VuInterval = TimeSpan.FromMilliseconds(40);
    public static readonly TimeSpan PersistDelay = TimeSpan.FromSeconds(1);

    private readonly MixerConfig _cfg;
    private readonly object _sync;
    private readonly Action _persist;
    private readonly Func<IAudioBackend> _factory;
    private readonly Func<long> _nowMs;

    private IAudioBackend? _backend;
    private Thread? _thread;
    private volatile bool _stop;

    private List<AudioSession> _sessions = new();
    private List<AudioDeviceDef> _devices = new();
    private MicState? _mic;
    private string? _device;

    private readonly HashSet<string> _applied = new();
    private readonly HashSet<string> _dirtyChannels = new();
    private readonly Dictionary<string, bool> _preMuteSessions = new();
    private bool? _preMuteMic;
    private bool _micVolumeDirty;
    private bool _micMuteDirty;
    private bool _muteAllDirty;
    private bool _refreshRequested = true;

    // Половина диапазона, а не MinValue: иначе now - _last... переполняется и сравнение даёт неверный результат.
    private long _lastRefresh = long.MinValue / 2;
    private long _lastVu = long.MinValue / 2;
    private long _persistDue = long.MaxValue;
    private int _vuSubscribers;
    private string? _lastStateJson;

    /// <summary>Состояние изменилось. Вызывается из потока, сделавшего изменение, или из потока микшера.</summary>
    public event Action<MixerState>? StateChanged;

    /// <summary>Новые уровни сигнала. Вызывается из потока микшера, только пока есть подписчики.</summary>
    public event Action<VuSample>? VuSampled;

    public MixerService(MixerConfig cfg, object sync, Action persist, Func<IAudioBackend> backendFactory, Func<long>? nowMs = null)
    {
        _cfg = cfg;
        _sync = sync;
        _persist = persist;
        _factory = backendFactory;
        _nowMs = nowMs ?? (() => Environment.TickCount64);
    }

    // ---------------------------------------------------------------- запуск

    /// <summary>Запускает поток микшера. Бэкенд создаётся внутри потока.</summary>
    public void Start()
    {
        if (_thread is not null) return;
        _stop = false;
        // Новый поток по умолчанию работает в MTA, как и нужно для COM-объектов звуковой подсистемы.
        _thread = new Thread(Run) { IsBackground = true, Name = "DeckPanel.Mixer" };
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
                Thread.Sleep(10);
            }
        }
        finally
        {
            _backend?.Dispose();
            _backend = null;
        }
    }

    /// <summary>Создаёт бэкенд. Вызывается из потока микшера; в тестах вызывается напрямую.</summary>
    public void Initialize()
    {
        try { _backend = _factory(); }
        catch (Exception) { _backend = null; } // нет звуковой подсистемы: микшер остаётся пустым
    }

    public void Dispose()
    {
        _stop = true;
        var thread = _thread;
        _thread = null;
        if (thread is not null)
        {
            thread.Join(TimeSpan.FromSeconds(3)); // бэкенд освободит сам поток микшера
            return;
        }
        _backend?.Dispose(); // потока не было (тесты): освобождаем здесь
        _backend = null;
    }

    // ------------------------------------------------------------- мутаторы

    public void SetVolume(string channel, string mix, double value)
    {
        if (!IsKnownChannel(channel) || !MixNames.IsValid(mix) || double.IsNaN(value)) return;
        value = Math.Round(Math.Clamp(value, 0, 100));

        lock (_sync)
        {
            var level = Level(channel);
            var old = mix == MixNames.Creator ? DisplayedCreator(channel) : level.Audience;
            var delta = value - old;

            if (mix == MixNames.Creator)
            {
                level.Creator = value;
                MarkEngaged(channel, level, keepCreator: true);
                if (_cfg.Link) level.Audience = Math.Clamp(level.Audience + delta, 0, 100);
            }
            else
            {
                level.Audience = value;
                if (_cfg.Link)
                {
                    var creatorNow = DisplayedCreator(channel);
                    level.Creator = Math.Clamp(creatorNow + delta, 0, 100);
                    MarkEngaged(channel, level, keepCreator: true);
                }
            }

            if (channel == Channels.Microphone) _micVolumeDirty = true;
            else _dirtyChannels.Add(channel);
            Touched();
        }
        RaiseChanged();
    }

    public void SetMute(string channel, string mix, bool muted)
    {
        if (!IsKnownChannel(channel) || !MixNames.IsValid(mix)) return;

        lock (_sync)
        {
            var level = Level(channel);
            var affectCreator = mix == MixNames.Creator || _cfg.Link;
            var affectAudience = mix == MixNames.Audience || _cfg.Link;

            if (affectCreator)
            {
                MarkEngaged(channel, level, keepCreator: false);
                level.CreatorMuted = muted;
                if (channel == Channels.Microphone) _micMuteDirty = true;
                else _dirtyChannels.Add(channel);
            }
            if (affectAudience) level.AudienceMuted = muted;
            Touched();
        }
        RaiseChanged();
    }

    public void SetMix(string mix)
    {
        if (!MixNames.IsValid(mix)) return;
        lock (_sync)
        {
            if (_cfg.ActiveMix == mix) return;
            _cfg.ActiveMix = mix;
            Touched();
        }
        RaiseChanged();
    }

    public void SetLink(bool link)
    {
        lock (_sync)
        {
            if (_cfg.Link == link) return;
            _cfg.Link = link;
            Touched();
        }
        RaiseChanged();
    }

    public void SetMuteAll(bool muted)
    {
        lock (_sync)
        {
            if (_cfg.MuteAll == muted) return;
            _cfg.MuteAll = muted;
            _muteAllDirty = true;
            _micMuteDirty = true;
            Touched();
        }
        RaiseChanged();
    }

    /// <summary>Привязывает приложение (по имени процесса) к каналу. Возвращает false, если канал неизвестен.</summary>
    public bool AssignApp(string process, string channel)
    {
        if (string.IsNullOrWhiteSpace(process) || !IsKnownChannel(channel) || channel == Channels.Microphone) return false;
        var key = NormalizeProcess(process);

        lock (_sync)
        {
            _cfg.Rules[key] = channel;
            // сессии этого приложения нужно применить заново уже с настройками нового канала
            foreach (var s in _sessions.Where(s => NormalizeProcess(s.Process) == key))
                _applied.Remove(s.Id);
            Touched();
        }
        RaiseChanged();
        return true;
    }

    public void SubscribeVu() => Interlocked.Increment(ref _vuSubscribers);

    public void UnsubscribeVu()
    {
        int current, next;
        do
        {
            current = Volatile.Read(ref _vuSubscribers);
            next = Math.Max(0, current - 1);
        } while (Interlocked.CompareExchange(ref _vuSubscribers, next, current) != current);
    }

    public int VuSubscribers => Volatile.Read(ref _vuSubscribers);

    public bool SetDefaultDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        bool success;
        lock (_sync)
        {
            if (_backend is null) return false;
            success = _backend.SetDefaultDevice(deviceId);
            if (success) _refreshRequested = true;
        }
        if (success) RaiseChanged();
        return success;
    }

    public bool SetAudienceDevice(string? deviceId)
    {
        lock (_sync)
        {
            _cfg.AudienceDeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
            Touched();
        }
        RaiseChanged();
        return true;
    }

    public void SetDeviceVolume(string deviceId, float? volume, bool? muted)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;
        lock (_sync)
        {
            _backend?.SetDeviceVolume(deviceId, volume, muted);
            _refreshRequested = true;
        }
        RaiseChanged();
    }

    public IReadOnlyList<AudioDeviceDef> GetDevices()
    {
        lock (_sync) return _devices.ToList();
    }

    // ------------------------------------------------------------- состояние

    public MixerState GetState()
    {
        lock (_sync) return BuildState();
    }

    private MixerState BuildState()
    {
        var channels = new List<ChannelState>();
        foreach (var info in Channels.All)
        {
            var level = _cfg.Channels.GetValueOrDefault(info.Id);
            var engaged = level?.Engaged == true;
            var available = info.Id switch
            {
                Channels.Microphone => _mic is not null,
                Channels.LineIn => false, // физического входа у программного микшера нет
                _ => true,
            };
            channels.Add(new ChannelState(
                info.Id,
                DisplayedCreator(info.Id),
                level?.Audience ?? 100,
                DisplayedCreatorMuted(info.Id),
                level?.AudienceMuted ?? false,
                available,
                engaged || info.Id == Channels.Microphone));
        }

        var apps = _sessions
            .GroupBy(s => NormalizeProcess(s.Process))
            .Select(g =>
            {
                var first = g.First();
                return new AppState(
                    first.Process,
                    first.Name,
                    ChannelOf(first),
                    Math.Round(g.Max(s => s.Volume) * 100),
                    g.All(s => s.Muted),
                    g.Any(s => s.Active));
            })
            .OrderByDescending(a => a.Active)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new MixerState(_cfg.ActiveMix, _cfg.Link, _cfg.MuteAll, _device, channels, apps, _devices, _cfg.AudienceDeviceId);
    }

    /// <summary>Громкость канала Creator, как её видит пользователь: заданная, если канал управляет приложениями, иначе текущая из Windows.</summary>
    private double DisplayedCreator(string channel)
    {
        var level = _cfg.Channels.GetValueOrDefault(channel);
        if (channel == Channels.Microphone) return _mic is { } m ? Math.Round(m.Volume * 100) : level?.Creator ?? 100;
        if (level?.Engaged == true) return level.Creator;
        var vols = _sessions.Where(s => ChannelOf(s) == channel).Select(s => s.Volume).ToList();
        return vols.Count > 0 ? Math.Round(vols.Max() * 100) : level?.Creator ?? 100;
    }

    private bool DisplayedCreatorMuted(string channel)
    {
        var level = _cfg.Channels.GetValueOrDefault(channel);
        if (channel == Channels.Microphone) return _mic?.Muted ?? level?.CreatorMuted ?? false;
        if (level?.Engaged == true) return level.CreatorMuted;
        var inChannel = _sessions.Where(s => ChannelOf(s) == channel).ToList();
        return inChannel.Count > 0 && inChannel.All(s => s.Muted);
    }

    // ------------------------------------------------------------ цикл работы

    /// <summary>
    /// Один проход цикла микшера: применяет накопленные изменения, раз в секунду перечитывает сессии,
    /// при наличии подписчиков снимает уровни. Вызывать только из потока микшера.
    /// </summary>
    public void Step()
    {
        var backend = _backend;
        var now = _nowMs();
        if (backend is null)
        {
            // Нет звуковой подсистемы: панель всё равно получает поток уровней, но нулевой.
            if (VuSubscribers > 0 && now - _lastVu >= VuInterval.TotalMilliseconds)
            {
                _lastVu = now;
                VuSampled?.Invoke(new VuSample(
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    Channels.All.ToDictionary(c => c.Id, _ => 0)));
            }
            return;
        }

        // 1. перечитать сессии
        bool refresh;
        lock (_sync)
            refresh = _refreshRequested || now - _lastRefresh >= RefreshInterval.TotalMilliseconds;
        if (refresh)
        {
            IReadOnlyList<AudioSession> sessions;
            MicState? mic = null;
            string? device;
            IReadOnlyList<AudioDeviceDef> devices;
            try
            {
                sessions = backend.GetSessions();
                mic = backend.GetMic();
                device = backend.DeviceName;
                devices = backend.GetDevices();
            }
            catch (Exception)
            {
                sessions = Array.Empty<AudioSession>();
                device = null;
                devices = Array.Empty<AudioDeviceDef>();
            }

            lock (_sync)
            {
                _sessions = sessions.ToList();
                _mic = mic;
                _device = device;
                _devices = devices.ToList();
                _lastRefresh = now;
                _refreshRequested = false;
                var live = _sessions.Select(s => s.Id).ToHashSet();
                _applied.RemoveWhere(id => !live.Contains(id));
                foreach (var gone in _preMuteSessions.Keys.Where(id => !live.Contains(id)).ToList())
                    _preMuteSessions.Remove(gone);
            }
        }

        // 2. применить изменения к звуку
        ApplyPending(backend);

        // 3. разослать состояние, если оно изменилось
        if (refresh) RaiseChangedIfDifferent();

        // 4. отложенное сохранение конфига
        lock (_sync)
        {
            if (_persistDue != long.MaxValue && now >= _persistDue)
            {
                _persistDue = long.MaxValue;
                try { _persist(); } catch (IOException) { /* повторим при следующем изменении */ }
            }
        }

        // 5. уровни сигнала
        if (VuSubscribers > 0 && now - _lastVu >= VuInterval.TotalMilliseconds)
        {
            _lastVu = now;
            SampleVu(backend, now);
        }
    }

    private sealed record SessionAction(string Id, float? Volume, bool? Muted);

    private void ApplyPending(IAudioBackend backend)
    {
        var actions = new List<SessionAction>();
        float? micVolume = null;
        bool? micMuted = null;

        lock (_sync)
        {
            var muteAll = _cfg.MuteAll;
            foreach (var s in _sessions)
            {
                var channel = ChannelOf(s);
                var level = _cfg.Channels.GetValueOrDefault(channel);
                var engaged = level?.Engaged == true;
                var restoring = !muteAll && _preMuteSessions.ContainsKey(s.Id);
                var needs = !_applied.Contains(s.Id) || _dirtyChannels.Contains(channel) || _muteAllDirty || restoring;
                if (!needs) continue;

                float? volume = engaged ? (float)(level!.Creator / 100.0) : null;
                bool? muted = null;

                if (muteAll)
                {
                    _preMuteSessions.TryAdd(s.Id, s.Muted);
                    muted = true;
                }
                else if (restoring)
                {
                    var before = _preMuteSessions[s.Id];
                    _preMuteSessions.Remove(s.Id);
                    muted = engaged ? level!.CreatorMuted : before;
                }
                else if (engaged)
                {
                    muted = level!.CreatorMuted;
                }

                _applied.Add(s.Id);
                if (volume is null && muted is null) continue;
                actions.Add(new SessionAction(s.Id, volume, muted));
            }

            if (_micVolumeDirty || _micMuteDirty)
            {
                var level = Level(Channels.Microphone);
                if (_micVolumeDirty && level.Engaged) micVolume = (float)(level.Creator / 100.0);
                if (_micMuteDirty)
                {
                    if (muteAll)
                    {
                        _preMuteMic ??= _mic?.Muted ?? false;
                        micMuted = true;
                    }
                    else if (_preMuteMic is { } before)
                    {
                        _preMuteMic = null;
                        micMuted = level.Engaged ? level.CreatorMuted : before;
                    }
                    else if (level.Engaged) micMuted = level.CreatorMuted;
                }
            }

            _dirtyChannels.Clear();
            _muteAllDirty = false;
            _micVolumeDirty = false;
            _micMuteDirty = false;
        }

        if (actions.Count == 0 && micVolume is null && micMuted is null) return;

        foreach (var a in actions)
        {
            try { backend.SetSession(a.Id, a.Volume, a.Muted); }
            catch (Exception) { /* сессия закрылась между перечитыванием и применением */ }
        }
        if (micVolume is not null || micMuted is not null)
        {
            try { backend.SetMic(micVolume, micMuted); }
            catch (Exception) { }
        }

        // Отражаем применённое в кэше, чтобы панель не увидела старые значения до следующего перечитывания.
        lock (_sync)
        {
            for (var i = 0; i < _sessions.Count; i++)
            {
                var a = actions.FirstOrDefault(x => x.Id == _sessions[i].Id);
                if (a is null) continue;
                _sessions[i] = _sessions[i] with
                {
                    Volume = a.Volume ?? _sessions[i].Volume,
                    Muted = a.Muted ?? _sessions[i].Muted,
                };
            }
            if (_mic is { } m && (micVolume is not null || micMuted is not null))
                _mic = new MicState(micVolume ?? m.Volume, micMuted ?? m.Muted);
        }
        RaiseChangedIfDifferent();
    }

    private void SampleVu(IAudioBackend backend, long now)
    {
        List<(string Id, string Channel)> targets;
        bool hasMic;
        lock (_sync)
        {
            targets = _sessions.Select(s => (s.Id, ChannelOf(s))).ToList();
            hasMic = _mic is not null;
        }

        var peaks = Channels.All.ToDictionary(c => c.Id, _ => 0f);
        foreach (var (id, channel) in targets)
        {
            try { peaks[channel] = Math.Max(peaks[channel], backend.GetPeak(id)); }
            catch (Exception) { }
        }
        if (hasMic)
        {
            try { peaks[Channels.Microphone] = backend.GetMicPeak(); }
            catch (Exception) { }
        }

        VuSampled?.Invoke(new VuSample(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            peaks.ToDictionary(kv => kv.Key, kv => VuMath.PeakToLevel(kv.Value))));
    }

    // ---------------------------------------------------------------- помощники

    private static bool IsKnownChannel(string? id) => id is not null && Channels.All.Any(c => c.Id == id);

    private ChannelLevel Level(string channel)
    {
        if (!_cfg.Channels.TryGetValue(channel, out var level))
            _cfg.Channels[channel] = level = new ChannelLevel();
        return level;
    }

    /// <summary>
    /// Включает управление каналом. Если канал до этого был не тронут, а новая громкость не задана явно,
    /// берём текущую из Windows, чтобы действие (например, mute) не меняло громкость.
    /// </summary>
    private void MarkEngaged(string channel, ChannelLevel level, bool keepCreator)
    {
        if (level.Engaged) return;
        if (!keepCreator) level.Creator = DisplayedCreator(channel);
        level.Engaged = true;
    }

    private string ChannelOf(AudioSession s)
    {
        if (s.IsSystem) return Channels.System;
        if (_cfg.Rules.TryGetValue(NormalizeProcess(s.Process), out var channel) && IsKnownChannel(channel)) return channel;
        return IsKnownChannel(_cfg.FallbackChannel) ? _cfg.FallbackChannel : Channels.Game;
    }

    public static string NormalizeProcess(string process)
    {
        var p = process.Trim().ToLowerInvariant();
        return p.EndsWith(".exe", StringComparison.Ordinal) ? p[..^4] : p;
    }

    private void Touched(long? now = null) => _persistDue = (now ?? _nowMs()) + (long)PersistDelay.TotalMilliseconds;

    private void RaiseChanged()
    {
        var state = GetState();
        lock (_sync) _lastStateJson = JsonSerializer.Serialize(state, ProtocolJson.Options);
        StateChanged?.Invoke(state);
    }

    private void RaiseChangedIfDifferent()
    {
        MixerState state;
        string json;
        lock (_sync)
        {
            state = BuildState();
            json = JsonSerializer.Serialize(state, ProtocolJson.Options);
            if (json == _lastStateJson) return;
            _lastStateJson = json;
        }
        StateChanged?.Invoke(state);
    }
}
