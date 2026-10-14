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

    private SerialPort? _port;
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
            var ports = SerialPort.GetPortNames();
            if (ports.Length == 0)
            {
                _log.LogDebug("COM-порты для подключения контроллера не обнаружены.");
                return;
            }

            foreach (var p in ports)
            {
                if (ct.IsCancellationRequested) return;

                try
                {
                    var testPort = new SerialPort(p, hwCfg.BaudRate)
                    {
                        ReadTimeout = 1000,
                        WriteTimeout = 1000,
                        DtrEnable = true,
                        RtsEnable = true,
                    };
                    testPort.Open();

                    // Отправляем PING для проверки
                    testPort.WriteLine("PING");
                    var reply = testPort.ReadLine()?.Trim();
                    if (reply is "PONG" or "WELCOME" || reply?.StartsWith("DECKPANEL") == true)
                    {
                        _port = testPort;
                        _log.LogInformation("Обнаружен и подключен контроллер DeckPanel на порту {Port}!", p);
                        OnConnected();
                        return;
                    }

                    // Если контроллер молчит при PING, но это единственный USB-Serial порт, подключаемся
                    if (ports.Length == 1)
                    {
                        _port = testPort;
                        _log.LogInformation("Подключен единственный доступный порт {Port} (скорость {Baud})", p, hwCfg.BaudRate);
                        OnConnected();
                        return;
                    }

                    testPort.Close();
                }
                catch (Exception)
                {
                    // Порт занят другим приложением или недоступен
                }
            }
        }
        else
        {
            try
            {
                var sp = new SerialPort(portName, hwCfg.BaudRate)
                {
                    ReadTimeout = 1000,
                    WriteTimeout = 1000,
                    DtrEnable = true,
                    RtsEnable = true,
                };
                sp.Open();
                _port = sp;
                _log.LogInformation("Успешно открыт COM-порт {Port} для DeckPanel", portName);
                OnConnected();
            }
            catch (Exception ex)
            {
                _log.LogDebug("Не удалось открыть COM-порт {Port}: {Message}", portName, ex.Message);
            }
        }
    }

    private void OnConnected()
    {
        SendLine($"WELCOME DeckPanel {_state.Version}");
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
