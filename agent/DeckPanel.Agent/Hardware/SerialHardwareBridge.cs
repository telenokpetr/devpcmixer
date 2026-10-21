using System.IO.Ports;
using DeckPanel.Core.Actions;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Hardware;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Protocol;
using DeckPanel.Core.State;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DeckPanel.Agent.Hardware;

/// <summary>
/// Аппаратный мост: обеспечивает двустороннюю связь между агентом DeckPanel и физическими
/// контроллерами на базе ESP32 / Arduino / CrowPanel через USB-Serial COM-порт.
/// Поддерживает автоматический поиск порта, авто-переподключение при отключении кабеля,
/// и трансляцию громкости, mute, VU-метров и метрик.
/// </summary>
public sealed class SerialHardwareBridge : BackgroundService
{
    private readonly AgentState _state;
    private readonly MixerService _mixer;
    private readonly ActionsService _actions;
    private readonly MetricsService _metrics;
    private readonly ILogger<SerialHardwareBridge> _log;
    private bool _portWarned;

    private SerialPort? _port;
    private DeckPanel.Core.Hardware.IHardwareMicSink? _micSink;
    private DateTimeOffset _lastMicFrame = DateTimeOffset.MinValue;
    private DateTimeOffset _lastMicOn = DateTimeOffset.MinValue;
    private long _micFrames;
    private DateTimeOffset _micReport = DateTimeOffset.UtcNow;
    private readonly object _writeLock = new();
    private DateTimeOffset _lastVuSent = DateTimeOffset.MinValue;
    private static readonly TimeSpan VuThrottle = TimeSpan.FromMilliseconds(40); // 25 Гц

    public SerialHardwareBridge(
        AgentState state,
        MixerService mixer,
        ActionsService actions,
        MetricsService metrics,
        ILogger<SerialHardwareBridge> log)
    {
        _state = state;
        _mixer = mixer;
        _actions = actions;
        _metrics = metrics;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hwCfg = _state.Config.Hardware;
        if (!hwCfg.Enabled)
        {
            _log.LogInformation("Аппаратный мост (Hardware Serial Bridge) отключен в конфигурации.");
            return;
        }

        _log.LogInformation("Аппаратный мост DeckPanel запущен. Порт: {Port}, Скорость: {Baud}", hwCfg.PortName, hwCfg.BaudRate);

        // Подписываемся на события агента для передачи на консоль
        _mixer.StateChanged += OnMixerStateChanged;
        _state.Changed += _ => SyncAllTracks();
        _actions.StateChanged += OnActionsStateChanged;
        _metrics.Sampled += OnMetricsSampled;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (_port is null || !_port.IsOpen)
                {
                    TryConnect(stoppingToken);
                }

                if (_port is not null && _port.IsOpen)
                {
                    try
                    {
                        var line = await Task.Run(() => _port.ReadLine(), stoppingToken);
                        if (!string.IsNullOrWhiteSpace(line))
                        {
                            var cmd = HardwareProtocol.ParseLine(line);
                            if (cmd.Type == HardwareCommandType.MicFrame)
                            {
                                _lastMicFrame = DateTimeOffset.UtcNow;
                                _micFrames++;
                                if (_lastMicFrame - _micReport >= TimeSpan.FromSeconds(10))
                                {
                                    _log.LogDebug("Микрофон консоли: {Frames} кадров за {Seconds:F0} с", _micFrames, (_lastMicFrame - _micReport).TotalSeconds);
                                    _micFrames = 0;
                                    _micReport = _lastMicFrame;
                                }
                                if (hwCfg.Mic.Enabled && cmd.Samples is { } samples) _micSink?.Write(samples);
                                continue;
                            }
                            var reply = await HardwareProtocol.ExecuteCommandAsync(
                                cmd, _state, _mixer, _actions, hwCfg.VolumeStep, stoppingToken);

                            if (!string.IsNullOrEmpty(reply))
                            {
                                SendLine(reply);
                            }
                        }
                    }
                    catch (TimeoutException)
                    {
                        // Обычный таймаут при чтении порта, продолжаем
                        EnsureMicStream();
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _log.LogWarning("Сбой связи с аппаратным контроллером: {Message}. Переподключение...", ex.Message);
                        ClosePort();
                        await Task.Delay(2000, stoppingToken);
                    }
                }
                else
                {
                    await Task.Delay(3000, stoppingToken);
                }
            }
        }
        finally
        {
            _mixer.StateChanged -= OnMixerStateChanged;
            _actions.StateChanged -= OnActionsStateChanged;
            _metrics.Sampled -= OnMetricsSampled;
            ClosePort();
        }
    }

    private void TryConnect(CancellationToken ct)
    {
        var hwCfg = _state.Config.Hardware;
        var portName = hwCfg.PortName;

        if (string.Equals(portName, "auto", StringComparison.OrdinalIgnoreCase))
        {
            // Автопоиск трогает только USB-порты и только отвечающие на PING; остальные порты закрываются сразу.
            var candidates = UsbSerialPorts.Find();
            if (candidates.Count == 0)
            {
                _log.LogDebug("USB-порты для подключения контроллера не обнаружены.");
                return;
            }

            var found = SerialProbe.FindController(
                candidates,
                name => new SerialProbePort(name, hwCfg.BaudRate),
                (name, ex) => _log.LogDebug("Порт {Port} не подошёл: {Message}", name, ex.Message),
                ct);

            if (found is SerialProbePort probe)
            {
                _port = probe.Port;
                _log.LogInformation("Обнаружен и подключен контроллер DeckPanel на порту {Port}", probe.Port.PortName);
                OnConnected();
            }
            return;
        }

        SerialPort? sp = null;
        try
        {
            sp = new SerialPort(portName, hwCfg.BaudRate)
            {
                ReadTimeout = 1000,
                WriteTimeout = 1000,
                DtrEnable = true,
                RtsEnable = true,
            };
            sp.Open();
            _port = sp;
            sp = null; // порт передан мосту, закрывать здесь нельзя
            _portWarned = false;
            _log.LogInformation("Успешно открыт COM-порт {Port} для DeckPanel", portName);
            OnConnected();
        }
        catch (Exception ex)
        {
            // Одно предупреждение на обрыв: иначе в журнале не видно, что плата не подключена
            if (!_portWarned) { _portWarned = true; _log.LogWarning("Консоль не найдена: COM-порт {Port} недоступен ({Message}). Проверьте USB-кабель; агент будет пробовать каждые 3 с.", portName, ex.Message); }
            else _log.LogDebug("Не удалось открыть COM-порт {Port}: {Message}", portName, ex.Message);
        }
        finally
        {
            sp?.Dispose(); // не удалось открыть: освобождаем, чтобы порт не оставался занятым
        }
    }

    /// <summary>
    /// Плата перезагружается при открытии порта и теряет команды, посланные сразу после подключения. Пока кадры звука не идут,
    /// повторяем MIC_ON (и пересылаем состояние треков) раз в две секунды.
    /// </summary>
    private void EnsureMicStream()
    {
        var mic = _state.Config.Hardware.Mic;
        if (!mic.Enabled || _port is null || !_port.IsOpen) return;
        var now = DateTimeOffset.UtcNow;
        if (now - _lastMicFrame < TimeSpan.FromSeconds(3) || now - _lastMicOn < TimeSpan.FromSeconds(2)) return;
        _lastMicOn = now;
        SendLine(DeckPanel.Core.Hardware.HardwareMic.StartCommand);
        SyncAllTracks();
    }

    private bool _vuSubscribed;

    private void OnConnected()
    {
        // Микшер снимает уровни только при наличии подписчиков. Без этого VU на консоли работал бы,
        // лишь пока в браузере открыт экран микшера.
        if (!_vuSubscribed)
        {
            _mixer.SubscribeVu();
            _vuSubscribed = true;
        }
        SendLine($"WELCOME DeckPanel {_state.Version}");
        var micCfg = _state.Config.Hardware.Mic;
        micCfg.Clamp();
        if (micCfg.Enabled && _micSink is null) _micSink = new EspMicOutput(micCfg, _log);
        SendLine(micCfg.Enabled ? DeckPanel.Core.Hardware.HardwareMic.StartCommand : DeckPanel.Core.Hardware.HardwareMic.StopCommand);
        SyncAllTracks();
    }

    private void SyncAllTracks()
    {
        var activePage = _state.ActivePage;
        var mState = _mixer.GetState();
        for (var i = 0; i < 4; i++)
        {
            var t = activePage.Tracks.FirstOrDefault(x => x.Index == i);
            if (t is not null)
            {
                var line = HardwareProtocol.FormatTrackState(i, t, mState);
                SendLine(line);
            }
        }
    }

    private void OnMixerStateChanged(MixerState mState)
    {
        SyncAllTracks();
    }

    private void OnActionsStateChanged(ActionsStateMessage actionsState)
    {
        if (actionsState.Slots is null) return;
        foreach (var (idx, sState) in actionsState.Slots)
        {
            var name = string.IsNullOrEmpty(sState.Title) ? "None" : sState.Title.Replace(' ', '_');
            var icon = string.IsNullOrEmpty(sState.Icon) ? "⚡" : sState.Icon;
            var active = sState.Active ? 1 : 0;
            SendLine($"ACT {idx} {name} {icon} {active}");
        }
    }

    private void OnMetricsSampled(MetricsSample sample)
    {
        var line = HardwareProtocol.FormatMetrics(sample);
        SendLine(line);
    }

    public void SendVuLevels(IReadOnlyDictionary<string, int> levels)
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _lastVuSent < VuThrottle) return;
        _lastVuSent = now;

        var activePage = _state.ActivePage;
        var line = HardwareProtocol.FormatVuLevels(activePage, levels);
        SendLine(line);
    }

    private void SendLine(string text)
    {
        if (_port is null || !_port.IsOpen) return;
        lock (_writeLock)
        {
            try
            {
                _port.WriteLine(text);
            }
            catch (Exception)
            {
                // Ошибка записи — порт отвалился
            }
        }
    }

    private void ClosePort()
    {
        if (_vuSubscribed)
        {
            _mixer.UnsubscribeVu();
            _vuSubscribed = false;
        }
        lock (_writeLock)
        {
            if (_port is not null)
            {
                try
                {
                    if (_port.IsOpen) _port.Close();
                    _port.Dispose();
                }
                catch { }
                _port = null;
            }
        }
    }
}
