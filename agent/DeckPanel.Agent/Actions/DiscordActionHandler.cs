using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using DeckPanel.Core.Actions;

namespace DeckPanel.Agent.Actions;

/// <summary>
/// Плагин интеграции с Discord: управление Mute и Deafen через локальный Discord Named Pipe IPC
/// (\\.\pipe\discord-ipc-0) с автоматическим фоллбэком на глобальные хоткеи Windows.
/// </summary>
public sealed class DiscordActionHandler : IActionHandler
{
    private readonly ActionsService _service;
    private readonly ILogger<DiscordActionHandler> _log;

    private readonly CancellationTokenSource _cts = new();
    private NamedPipeClientStream? _pipe;
    private readonly object _sendLock = new();
    private int _disposed;

    private bool _connected;
    private bool _muted;
    private bool _deafened;
    private string? _username;

    // Идентификатор клиентского приложения Discord. Прямое управление голосом через локальный IPC возможно только
    // для зарегистрированного приложения, прошедшего авторизацию у пользователя, а выдуманный идентификатор Discord
    // отклоняет. Поэтому по умолчанию IPC выключен и работает запасной вариант на горячих клавишах.
    // Разработчик со своим приложением может задать идентификатор переменной окружения DECKPANEL_DISCORD_CLIENT_ID.
    private readonly string _clientId = Environment.GetEnvironmentVariable("DECKPANEL_DISCORD_CLIENT_ID")?.Trim() ?? "";

    public IReadOnlyList<ActionDescriptor> Descriptors { get; } = new[]
    {
        new ActionDescriptor(
            "discord.mute_toggle",
            "Mute микрофона (Discord)",
            ActionCategories.Discord,
            "🎙️",
            new[] { new ActionParamDef("hotkey", "Хоткей-фоллбэк", "text", null, "Ctrl+Shift+M") }),

        new ActionDescriptor(
            "discord.deafen_toggle",
            "Заглушить звук (Deafen Discord)",
            ActionCategories.Discord,
            "🎧",
            new[] { new ActionParamDef("hotkey", "Хоткей-фоллбэк", "text", null, "Ctrl+Shift+D") }),

        new ActionDescriptor(
            "discord.push_to_mute",
            "Push-to-Mute (Discord)",
            ActionCategories.Discord,
            "🤫",
            new[] { new ActionParamDef("hotkey", "Хоткей", "text", null, "Ctrl+Shift+M") }),

        new ActionDescriptor(
            "discord.push_to_talk",
            "Push-to-Talk (Discord)",
            ActionCategories.Discord,
            "🗣️",
            new[] { new ActionParamDef("hotkey", "Хоткей", "text", null, "Ctrl+Shift+T") }),
    };

    public DiscordActionHandler(ActionsService service, ILogger<DiscordActionHandler> log)
    {
        _service = service;
        _log = log;
        if (_clientId.Length == 0)
        {
            _log.LogInformation("Discord: IPC выключен (не задан DECKPANEL_DISCORD_CLIENT_ID), используются горячие клавиши.");
            return;
        }
        _ = RunConnectionLoopAsync(_cts.Token);
    }

    public Task<ActionResult> ExecuteAsync(
        string actionType,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken ct = default)
    {
        try
        {
            var key = actionType.ToLowerInvariant().Replace(':', '.');

            switch (key)
            {
                case "discord.mute_toggle":
                {
                    if (_connected && _pipe?.IsConnected == true)
                    {
                        var targetMute = !_muted;
                        _muted = targetMute;
                        SendDiscordFrame(new
                        {
                            cmd = "SET_VOICE_SETTINGS",
                            args = new { mute = targetMute },
                            nonce = Guid.NewGuid().ToString("N")
                        });
                        NotifyState();
                        return Task.FromResult(new ActionResult(true));
                    }

                    // Фоллбэк на хоткей
                    parameters.TryGetValue("hotkey", out var hk);
                    var combo = string.IsNullOrWhiteSpace(hk) ? "Ctrl+Shift+M" : hk;
                    BuiltinActionHandler.SimulateHotkey(combo);
                    _muted = !_muted;
                    NotifyState();
                    return Task.FromResult(new ActionResult(true));
                }

                case "discord.deafen_toggle":
                {
                    if (_connected && _pipe?.IsConnected == true)
                    {
                        var targetDeaf = !_deafened;
                        _deafened = targetDeaf;
                        SendDiscordFrame(new
                        {
                            cmd = "SET_VOICE_SETTINGS",
                            args = new { deaf = targetDeaf },
                            nonce = Guid.NewGuid().ToString("N")
                        });
                        NotifyState();
                        return Task.FromResult(new ActionResult(true));
                    }

                    // Фоллбэк на хоткей
                    parameters.TryGetValue("hotkey", out var hk);
                    var combo = string.IsNullOrWhiteSpace(hk) ? "Ctrl+Shift+D" : hk;
                    BuiltinActionHandler.SimulateHotkey(combo);
                    _deafened = !_deafened;
                    NotifyState();
                    return Task.FromResult(new ActionResult(true));
                }

                case "discord.push_to_mute":
                {
                    parameters.TryGetValue("hotkey", out var hk);
                    var combo = string.IsNullOrWhiteSpace(hk) ? "Ctrl+Shift+M" : hk;
                    BuiltinActionHandler.SimulateHotkey(combo);
                    return Task.FromResult(new ActionResult(true));
                }

                case "discord.push_to_talk":
                {
                    parameters.TryGetValue("hotkey", out var hk);
                    var combo = string.IsNullOrWhiteSpace(hk) ? "Ctrl+Shift+T" : hk;
                    BuiltinActionHandler.SimulateHotkey(combo);
                    return Task.FromResult(new ActionResult(true));
                }

                default:
                    return Task.FromResult(new ActionResult(false, $"Неизвестное действие: {actionType}"));
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning("Ошибка выполнения действия Discord {Action}: {Message}", actionType, ex.Message);
            return Task.FromResult(new ActionResult(false, ex.Message));
        }
    }

    private void NotifyState()
    {
        _service.UpdateDiscordState(new DiscordState(_connected, _muted, _deafened, _username));
    }

    private async Task RunConnectionLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                NamedPipeClientStream? connectedPipe = null;

                // Перебираем каналы discord-ipc-0 .. discord-ipc-9
                for (var i = 0; i < 10; i++)
                {
                    try
                    {
                        var pipeName = $"discord-ipc-{i}";
                        var p = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                        using var timeoutCts = new CancellationTokenSource(100);
                        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
                        await p.ConnectAsync(linkedCts.Token);
                        connectedPipe = p;
                        _log.LogInformation("Подключено к каналу {Pipe}", pipeName);
                        break;
                    }
                    catch
                    {
                        // канал не существует или занят
                    }
                }

                if (connectedPipe is null)
                {
                    _connected = false;
                    NotifyState();
                    await Task.Delay(5000, ct);
                    continue;
                }

                _pipe = connectedPipe;

                // 1. Рукопожатие: Opcode 0
                SendHandshake();

                // 2. Чтение входящих сообщений
                await ProcessIncomingFramesAsync(_pipe, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogDebug("Сессия Discord Named Pipe завершена: {Message}", ex.Message);
            }
            finally
            {
                _connected = false;
                _pipe?.Dispose();
                _pipe = null;
                NotifyState();
            }

            await Task.Delay(3000, ct);
        }
    }

    private void SendHandshake()
    {
        var handshake = new { v = 1, client_id = _clientId };
        var json = JsonSerializer.Serialize(handshake);
        var bytes = Encoding.UTF8.GetBytes(json);

        SendRaw(0, bytes);
    }

    private void SendDiscordFrame(object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        var bytes = Encoding.UTF8.GetBytes(json);
        SendRaw(1, bytes);
    }

    private void SendRaw(int opcode, byte[] payload)
    {
        if (_pipe is null || !_pipe.IsConnected) return;

        lock (_sendLock)
        {
            try
            {
                using var ms = new MemoryStream();
                using var writer = new BinaryWriter(ms);
                writer.Write(opcode);
                writer.Write(payload.Length);
                writer.Write(payload);
                var full = ms.ToArray();
                _pipe.Write(full, 0, full.Length);
                _pipe.Flush();
            }
            catch (Exception ex)
            {
                _log.LogDebug("Ошибка отправки кадра Discord: {Message}", ex.Message);
            }
        }
    }

    private async Task ProcessIncomingFramesAsync(NamedPipeClientStream stream, CancellationToken ct)
    {
        var header = new byte[8];

        while (!ct.IsCancellationRequested && stream.IsConnected)
        {
            // Читаем заголовок 8 байт (opcode: int32, length: int32)
            var read = await ReadExactAsync(stream, header, 0, 8, ct);
            if (!read) break;

            var opcode = BitConverter.ToInt32(header, 0);
            var length = BitConverter.ToInt32(header, 4);

            if (length < 0 || length > 10 * 1024 * 1024) break; // Защита от мусора

            var body = new byte[length];
            if (length > 0)
            {
                var bodyRead = await ReadExactAsync(stream, body, 0, length, ct);
                if (!bodyRead) break;
            }

            HandleFrame(opcode, body);
        }
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken ct)
    {
        var total = 0;
        while (total < count)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset + total, count - total), ct);
            if (read == 0) return false;
            total += read;
        }
        return true;
    }

    private void HandleFrame(int opcode, byte[] body)
    {
        try
        {
            if (opcode == 1) // Frame
            {
                var json = Encoding.UTF8.GetString(body);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("cmd", out var cmdProp) && cmdProp.GetString() == "DISPATCH")
                {
                    if (root.TryGetProperty("evt", out var evtProp))
                    {
                        var evt = evtProp.GetString();
                        if (evt == "READY")
                        {
                            _connected = true;
                            if (root.TryGetProperty("data", out var data) &&
                                data.TryGetProperty("user", out var user) &&
                                user.TryGetProperty("username", out var uname))
                            {
                                _username = uname.GetString();
                            }

                            _log.LogInformation("Discord подключен, пользователь: {User}", _username ?? "неизвестно");

                            // Запрашиваем настройки голоса и подписываемся
                            SendDiscordFrame(new
                            {
                                cmd = "GET_VOICE_SETTINGS",
                                nonce = Guid.NewGuid().ToString("N")
                            });

                            SendDiscordFrame(new
                            {
                                cmd = "SUBSCRIBE",
                                evt = "VOICE_SETTINGS_UPDATE",
                                nonce = Guid.NewGuid().ToString("N")
                            });

                            NotifyState();
                        }
                        else if (evt == "VOICE_SETTINGS_UPDATE")
                        {
                            ParseVoiceSettings(root);
                        }
                    }
                }
                else if (root.TryGetProperty("cmd", out var c) && c.GetString() == "GET_VOICE_SETTINGS")
                {
                    ParseVoiceSettings(root);
                }
            }
            else if (opcode == 2) // Close
            {
                _connected = false;
                NotifyState();
            }
            else if (opcode == 3) // Ping
            {
                SendRaw(4, body); // Pong
            }
        }
        catch (Exception ex)
        {
            _log.LogDebug("Ошибка разбора кадра Discord: {Message}", ex.Message);
        }
    }

    private void ParseVoiceSettings(JsonElement root)
    {
        if (root.TryGetProperty("data", out var data))
        {
            if (data.TryGetProperty("mute", out var mProp))
            {
                _muted = mProp.GetBoolean();
            }
            if (data.TryGetProperty("deaf", out var dProp))
            {
                _deafened = dProp.GetBoolean();
            }
            NotifyState();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _cts.Cancel();
        _cts.Dispose();
        _pipe?.Dispose();
    }
}
