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
    public static readonly TimeSpan OutputVolumeInterval = TimeSpan.FromMilliseconds(100);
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
    private readonly Dictionary<string, (float? Volume, bool? Muted)> _pendingDeviceVolumes = new();
    private readonly HashSet<(int Pid, string Device)> _outputApplied = new();
    private readonly Dictionary<string, bool> _outputReset = new(); // приложения, которым нужно вернуть устройство по умолчанию
    private readonly Dictionary<string, float?> _resetApps = new(); // приложения, которым только что сбросили свои настройки, и громкость для возврата
    private readonly Dictionary<string, bool> _preMuteSessions = new();
    private bool? _preMuteMic;
    private bool _micVolumeDirty;
    private bool _micMuteDirty;
    private bool _muteAllDirty;
    private bool _refreshRequested = true;

    // Половина диапазона, а не MinValue: иначе now - _last... переполняется и сравнение даёт неверный результат.
    private long _lastRefresh = long.MinValue / 2;
    private long _lastVu = long.MinValue / 2;
    private long _lastOutputVolume = long.MinValue / 2;
    private long _persistDue = long.MaxValue;
    private int _vuSubscribers;
    private string? _lastStateJson;

    /// <summary>Состояние изменилось. Вызывается из потока, сделавшего изменение, или из потока микшера.</summary>
    public event Action<MixerState>? StateChanged;

    /// <summary>Новые уровни сигнала. Вызывается из потока микшера, только пока есть подписчики.</summary>
    public event Action<VuSample>? VuSampled;

    // Выход Audience. Движок создаётся лениво в потоке микшера, чтобы его сбой не мешал старту агента.
    private readonly Func<IAudienceEngine>? _audienceFactory;
    private IAudienceEngine? _audience;
    private bool _audienceFailed;
    private AudienceStatus _audienceStatus = AudienceStatus.Off;
    private string? _audienceFeedKey;

    public MixerService(
        MixerConfig cfg,
        object sync,
        Action persist,
        Func<IAudioBackend> backendFactory,
        Func<long>? nowMs = null,
        Func<IAudienceEngine>? audienceFactory = null)
    {
        _cfg = cfg;
        _sync = sync;
        _persist = persist;
        _factory = backendFactory;
        _nowMs = nowMs ?? (() => Environment.TickCount64);
        _audienceFactory = audienceFactory;
        // «Mute all» не переживает перезапуск агента: прежние состояния сессий хранятся только в памяти, и после
        // перезапуска их уже не вернуть. Поэтому при запуске режим снимается, а звук возвращается всем сессиям.
        if (_cfg.MuteAll)
        {
            _cfg.MuteAll = false;
            _muteAllDirty = true;
            _micMuteDirty = true;
        }
    }

    /// <summary>«Mute all» включён или выключен; второй параметр — откуда пришла команда (для журнала: кто выключил звук).</summary>
    public event Action<bool, string>? MuteAllChanged;

    /// <summary>Снимает «Mute all», когда пользователь включает звук отдельного канала или приложения: иначе кнопка ничего не делает.</summary>
    private bool ReleaseMuteAllLocked()
    {
        if (!_cfg.MuteAll) return false;
        _cfg.MuteAll = false;
        _muteAllDirty = true;
        _micMuteDirty = true;
        return true;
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
            DisposeAudience();
            _backend?.Dispose();
            _backend = null;
        }
    }

    private void DisposeAudience()
    {
        var engine = _audience;
        _audience = null;
        try { engine?.Dispose(); } catch (Exception) { /* при выходе ошибки закрытия не важны */ }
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
        DisposeAudience();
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
        var released = false;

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
            if (!muted && affectCreator && ReleaseMuteAllLocked()) released = true;
            Touched();
        }
        if (released) MuteAllChanged?.Invoke(false, "включение звука канала " + channel);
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

    public void SetMuteAll(bool muted, [System.Runtime.CompilerServices.CallerFilePath] string? source = null)
    {
        lock (_sync)
        {
            if (_cfg.MuteAll == muted) return;
            _cfg.MuteAll = muted;
            _muteAllDirty = true;
            _micMuteDirty = true;
            Touched();
        }
        MuteAllChanged?.Invoke(muted, System.IO.Path.GetFileNameWithoutExtension(source ?? "?"));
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

    /// <summary>
    /// Задаёт громкость и mute одного приложения (всех его сессий). Это приоритетнее фейдера канала, пока не вызван сброс.
    /// Возвращает false при пустом имени или громкости вне 0..100.
    /// </summary>
    public bool SetApp(string process, double? volume, bool? muted, bool reset = false)
    {
        if (string.IsNullOrWhiteSpace(process)) return false;
        if (volume is { } v0 && (double.IsNaN(v0) || v0 < 0 || v0 > 100)) return false;
        var key = NormalizeProcess(process);
        var released = false;

        lock (_sync)
        {
            var mine = _sessions.Where(s => NormalizeProcess(s.Process) == key).ToList();
            if (reset)
            {
                // Громкость, которую приложение имело у нас, возвращаем: канал без фейдера её сам не вернёт
                if (_cfg.AppOverrides.Remove(key, out var old)) _resetApps[key] = old.Volume is { } ov ? (float)(ov / 100.0) : null;
            }
            else
            {
                if (!_cfg.AppOverrides.TryGetValue(key, out var o)) _cfg.AppOverrides[key] = o = new AppOverride();
                if (volume is { } v) o.Volume = v;
                if (muted is { } m)
                {
                    o.Muted = m;
                    if (!m && ReleaseMuteAllLocked()) released = true;
                    // Запоминаем громкость: mute при включённом Audience делается тихой громкостью, и вернуть её после снятия нужно знать откуда
                    o.Volume ??= mine.Count > 0 ? Math.Round(mine.Max(s => s.Volume) * 100) : 100;
                }
            }
            foreach (var s in mine) _applied.Remove(s.Id);
            Touched();
        }
        if (released) MuteAllChanged?.Invoke(false, "включение звука приложения " + key);
        RaiseChanged();
        return true;
    }

    /// <summary>
    /// Назначает приложению устройство вывода (null: по умолчанию). Работает там, где Windows это позволяет.
    /// false при пустом имени процесса.
    /// </summary>
    public bool SetAppOutput(string process, string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(process)) return false;
        var key = NormalizeProcess(process);
        lock (_sync)
        {
            if (string.IsNullOrEmpty(deviceId))
            {
                if (_cfg.AppOutputs.Remove(key))
                    _outputReset[key] = true; // вернуть устройство по умолчанию его процессам
            }
            else
            {
                _cfg.AppOutputs[key] = deviceId;
                _outputReset.Remove(key);
            }
            // применить заново ко всем процессам приложения
            _outputApplied.RemoveWhere(p => _sessions.Any(s => s.ProcessId == p.Pid && NormalizeProcess(s.Process) == key));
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
            // Беззвучный Creator mute устроен по-разному при включённом и выключенном Audience, поэтому каналы применяем заново.
            foreach (var channel in Channels.All) _dirtyChannels.Add(channel.Id);
            Touched();
        }
        RaiseChanged();
        return true;
    }

    public void SetDeviceVolume(string deviceId, float? volume, bool? muted)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;
        if (volume is { } scalar && !float.IsFinite(scalar)) return;
        if (volume is not null) volume = Math.Clamp(volume.Value, 0f, 1f);
        lock (_sync)
        {
            if (!_devices.Any(d => d.Id == deviceId && d.VolumeAvailable)) return;
            _pendingDeviceVolumes.TryGetValue(deviceId, out var previous);
            _pendingDeviceVolumes[deviceId] = (volume ?? previous.Volume, muted ?? previous.Muted);
        }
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
                level?.AudienceMuted ?? DefaultAudienceMuted(info.Id),
                available,
                engaged || info.Id == Channels.Microphone));
        }

        var apps = _sessions
            .Where(s => !IsSelf(s))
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
                    g.Any(s => s.Active),
                    _cfg.AppOverrides.ContainsKey(NormalizeProcess(first.Process)),
                    _cfg.AppOutputs.GetValueOrDefault(NormalizeProcess(first.Process)),
                    (g.FirstOrDefault(s => s.Active) ?? first).DeviceId);
            })
            .OrderByDescending(a => a.Active)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new MixerState(_cfg.ActiveMix, _cfg.Link, _cfg.MuteAll, _device, channels, apps, _devices, _cfg.AudienceDeviceId, _audienceStatus, _backend?.CanRouteApps ?? false);
    }

    /// <summary>
    /// По умолчанию в эфир не попадают чат и системные звуки: голоса друзей из Discord и уведомления зрителям не нужны,
    /// а случайная трансляция чужого разговора неприятна. Включается переключением mute в миксе Audience.
    /// </summary>
    private static bool DefaultAudienceMuted(string channel) => channel is Channels.Chat or Channels.System;

    /// <summary>Имя процесса агента. Его сессии (захват и вывод Audience) не приложения пользователя и в списках не показываются.</summary>
    public const string SelfProcessName = "deckpanel.agent";

    private static bool IsSelf(AudioSession s) => NormalizeProcess(s.Process) == SelfProcessName;

    // ------------------------------------------------------------- выход Audience

    /// <summary>
    /// Набор источников для выхода Audience. Звук каждого приложения захватывается уже умноженным на громкость его сессии,
    /// поэтому усиление компенсирует эту громкость, и уровень Audience не зависит от уровня Creator.
    /// </summary>
    private AudienceFeed BuildAudienceFeed()
    {
        var device = _cfg.AudienceDeviceId;
        if (device is null) return AudienceFeed.Off;

        var sources = new List<AudienceSource>();
        // Сам агент в эфир не берётся никогда: его захват слышал бы собственный выход Audience, и получилась бы петля обратной связи
        foreach (var group in _sessions.Where(s => !s.IsSystem && s.ProcessId > 0 && !IsSelf(s)).GroupBy(s => NormalizeProcess(s.Process)))
        {
            var first = group.First();
            var channel = ChannelOf(first);
            if (channel is Channels.Microphone or Channels.LineIn or Channels.System) continue;

            var level = _cfg.Channels.GetValueOrDefault(channel);
            var audible = group.Where(s => !s.Muted).ToList();
            var sessionScalar = audible.Count > 0 ? audible.Max(s => s.Volume) : 0f;
            var amplitude = _cfg.MuteAll
                ? 0f
                : AudienceMath.Level(level?.Audience ?? 100, level?.AudienceMuted ?? DefaultAudienceMuted(channel));
            var compensation = AudienceMath.Compensation(sessionScalar, audible.Count == 0);

            sources.Add(new AudienceSource(group.Key, first.Process, (audible.FirstOrDefault() ?? first).ProcessId, channel, amplitude, compensation));
        }
        return new AudienceFeed(device, sources);
    }

    /// <summary>Передаёт движку актуальный набор источников. Дорогие операции движок выполняет в фоне.</summary>
    private void UpdateAudience()
    {
        if (_audienceFactory is null) return;

        AudienceFeed feed;
        lock (_sync) feed = BuildAudienceFeed();

        // движок нужен, только пока Audience включён; выключение останавливает и освобождает его
        if (feed.DeviceId is null && _audience is null) return;
        if (_audience is null)
        {
            if (_audienceFailed) return;
            try
            {
                _audience = _audienceFactory();
                _audience.StatusChanged += OnAudienceStatus;
            }
            catch (Exception ex)
            {
                _audienceFailed = true;
                SetAudienceStatus(new AudienceStatus(true, false, $"Выход Audience недоступен: {ex.Message}", 0));
                return;
            }
        }

        var key = feed.Key;
        if (key == _audienceFeedKey) return;
        _audienceFeedKey = key;

        AudienceStatus status;
        try { status = _audience.Update(feed); }
        catch (Exception ex) { status = new AudienceStatus(true, false, $"Ошибка выхода Audience: {ex.Message}", 0); }
        SetAudienceStatus(status);
    }

    private void OnAudienceStatus(AudienceStatus status) => SetAudienceStatus(status);

    private void SetAudienceStatus(AudienceStatus status)
    {
        lock (_sync)
        {
            if (_audienceStatus == status) return;
            _audienceStatus = status;
        }
        RaiseChangedIfDifferent();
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
        bool outputChanged = ApplyDeviceVolumes(backend);
        if (refresh || outputChanged || now - _lastOutputVolume >= OutputVolumeInterval.TotalMilliseconds)
        {
            _lastOutputVolume = now;
            try
            {
                if (backend.GetOutputVolume() is { } output)
                {
                    lock (_sync)
                    {
                        var index = _devices.FindIndex(d => d.Id == output.DeviceId && d.IsDefault && d.Flow == "render");
                        if (index >= 0)
                        {
                            var current = _devices[index];
                            if (current.Volume != output.Volume || current.Muted != output.Muted || current.VolumeAvailable != output.VolumeAvailable || current.VolumeSource != output.VolumeSource)
                            {
                                _devices[index] = current with { Volume = output.Volume, Muted = output.Muted, VolumeAvailable = output.VolumeAvailable, VolumeSource = output.VolumeSource };
                                outputChanged = true;
                            }
                        }
                    }
                }
            }
            catch (Exception) { /* отключение Bluetooth не останавливает микшер */ }
        }
        ApplyOutputs(backend);

        // 2б. выход Audience получает актуальные усиления сразу после применения громкости
        UpdateAudience();

        // 3. разослать состояние, если оно изменилось
        if (refresh || outputChanged) RaiseChangedIfDifferent();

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

    // COM-запись выполняется здесь, а не из потока WebSocket. Последнее значение жеста побеждает.
    private bool ApplyDeviceVolumes(IAudioBackend backend)
    {
        KeyValuePair<string, (float? Volume, bool? Muted)>[] work;
        lock (_sync)
        {
            work = _pendingDeviceVolumes.ToArray();
            _pendingDeviceVolumes.Clear();
        }
        foreach (var (id, value) in work)
        {
            try
            {
                backend.SetDeviceVolume(id, value.Volume, value.Muted);
                // Прочитать фактический результат, включая квантование громкости драйвером.
                var actual = backend.GetOutputVolume(id);
                lock (_sync)
                {
                    var index = _devices.FindIndex(d => d.Id == id);
                    if (index >= 0 && actual is not null)
                        _devices[index] = _devices[index] with { Volume = actual.Volume, Muted = actual.Muted, VolumeAvailable = actual.VolumeAvailable, VolumeSource = actual.VolumeSource };
                    else _refreshRequested = true;
                }
            }
            catch (Exception) { /* устройство могло отключиться */ }
        }
        return work.Length > 0;
    }

    /// <summary>Назначает устройства вывода процессам приложений, которым они заданы. Новые процессы подхватываются сами.</summary>
    private void ApplyOutputs(IAudioBackend backend)
    {
        if (!backend.CanRouteApps) return;
        var work = new List<(IReadOnlyList<int> Pids, string? Device, string Key)>();
        lock (_sync)
        {
            var known = _devices.Select(d => d.Id).ToHashSet();
            foreach (var group in _sessions.Where(s => !s.IsSystem && s.ProcessId > 0).GroupBy(s => NormalizeProcess(s.Process)))
            {
                var pids = group.Select(s => s.ProcessId).Distinct().ToList();
                if (_cfg.AppOutputs.TryGetValue(group.Key, out var device) && known.Contains(device))
                {
                    var fresh = pids.Where(p => !_outputApplied.Contains((p, device))).ToList();
                    if (fresh.Count > 0) work.Add((fresh, device, group.Key));
                }
                else if (_outputReset.ContainsKey(group.Key))
                {
                    work.Add((pids, null, group.Key));
                }
            }
            // сброс выполняется один раз; приложения, которых сейчас нет, у Windows уже сброшены только для живых процессов
            _outputReset.Clear();
            foreach (var (pids, device, _) in work)
                if (device is not null) foreach (var p in pids) _outputApplied.Add((p, device));
            _outputApplied.RemoveWhere(p => !_sessions.Any(s => s.ProcessId == p.Pid)); // закрытые процессы забываем
        }

        foreach (var (pids, device, _) in work)
        {
            try { backend.SetAppOutput(pids, device); }
            catch (Exception) { /* приложение закрылось между перечитыванием и назначением */ }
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
            var audienceOn = _cfg.AudienceDeviceId is not null;
            foreach (var s in _sessions)
            {
                // Собственные выводы агента (Audience, обработка микрофона, микрофон консоли) фейдерами не управляются:
                // иначе голос на виртуальном кабеле заглушался бы громкостью канала
                if (IsSelf(s)) continue;
                var channel = ChannelOf(s);
                var level = _cfg.Channels.GetValueOrDefault(channel);
                var engaged = level?.Engaged == true;
                var restoring = !muteAll && _preMuteSessions.ContainsKey(s.Id);
                var needs = !_applied.Contains(s.Id) || _dirtyChannels.Contains(channel) || _muteAllDirty || restoring;
                if (!needs) continue;

                var appKey = NormalizeProcess(s.Process);
                _cfg.AppOverrides.TryGetValue(appKey, out var app);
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
                else if (_muteAllDirty)
                {
                    muted = false;   // «Mute all» снят, а прежнее состояние сессии неизвестно (перезапуск, новая сессия): включаем звук
                }

                // Своя громкость и mute приложения приоритетнее канала
                if (app?.Volume is { } appVolume) volume = (float)(appVolume / 100.0);
                if (app?.Muted is { } appMuted && !muteAll) muted = appMuted;
                // После сброса приложение снова слушается канала; если канал ничего не задаёт, возвращаем то, что было до своих настроек
                if (_resetApps.TryGetValue(appKey, out var restore))
                {
                    volume ??= restore;
                    muted ??= false;
                }

                // Creator mute при включённом Audience делается почти нулевой громкостью, а не флагом mute: захват звука
                // приложения идёт после громкости сессии, и при mute зрители тоже ничего бы не услышали.
                // Громкость 0,001 это амплитуда 1e-6, минус 120 дБ: неслышно, но сигнал для захвата сохраняется.
                var creatorMuted = app?.Muted ?? (engaged && level!.CreatorMuted);
                if (!muteAll && audienceOn && creatorMuted)
                {
                    volume = AudienceMath.CreatorSilentVolume;
                    muted = false;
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
                    else if (_muteAllDirty) micMuted = false;
                }
            }

            _dirtyChannels.Clear();
            _resetApps.Clear();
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
        List<(string Id, string Channel, string App)> targets;
        bool hasMic;
        lock (_sync)
        {
            targets = _sessions.Select(s => (s.Id, ChannelOf(s), AppTrackPrefix + NormalizeProcess(s.Process))).ToList();
            hasMic = _mic is not null;
        }

        var peaks = Channels.All.ToDictionary(c => c.Id, _ => 0f);
        try
        {
            if (backend.GetOutputPeak() is { } outputPeak && float.IsFinite(outputPeak))
                peaks["master"] = outputPeak;
        }
        catch { /* endpoint meter temporarily unavailable */ }
        foreach (var (id, channel, app) in targets)
        {
            float peak;
            try { peak = backend.GetPeak(id); }
            catch (Exception) { continue; }
            peaks[channel] = Math.Max(peaks[channel], peak);
            // Треки отдельных приложений читают уровень по ключу app:<процесс>
            peaks[app] = Math.Max(peaks.GetValueOrDefault(app), peak);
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
            _cfg.Channels[channel] = level = new ChannelLevel { AudienceMuted = DefaultAudienceMuted(channel) };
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

    /// <summary>Префикс идентификатора трека, привязанного к одному приложению: app:&lt;имя процесса&gt;.</summary>
    public const string AppTrackPrefix = "app:";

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
