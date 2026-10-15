using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeckPanel.Core.Actions;

namespace DeckPanel.Agent.Actions;

/// <summary>
/// Плагин интеграции с OBS Studio по протоколу OBS WebSocket v5 (порт 4455).
/// Поддерживает автоматическое переподключение, аутентификацию по паролю (SHA256),
/// переключение сцен, запуск/остановку стрима и записи, живые статусы на кнопках панели.
/// </summary>
public sealed class ObsActionHandler : IActionHandler
{
    private readonly ActionsService _service;
    private readonly ILogger<ObsActionHandler> _log;

    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;
    private string _url = "ws://localhost:4455";
    private string _password = "";

    private bool _connected;
    private bool _streaming;
    private bool _recording;
    private string? _currentScene;
    private List<string> _scenes = new();

    public IReadOnlyList<ActionDescriptor> Descriptors { get; } = new[]
    {
        new ActionDescriptor(
            "obs.scene",
            "Переключить сцену OBS",
            ActionCategories.Obs,
            "🎬",
            new[] { new ActionParamDef("scene", "Название сцены", "text", null, "Game") }),

        new ActionDescriptor(
            "obs.stream_toggle",
            "Трансляция (OBS)",
            ActionCategories.Obs,
            "📡",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "obs.record_toggle",
            "Запись (OBS)",
            ActionCategories.Obs,
            "⏺️",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "obs.record_pause",
            "Пауза записи (OBS)",
            ActionCategories.Obs,
            "⏸️",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "obs.mute_source",
            "Mute источника OBS",
            ActionCategories.Obs,
            "🎙️",
            new[] { new ActionParamDef("inputName", "Имя источника (микрофон, захват игры)", "text", null, "Mic/Aux") }),
    };

    public ObsActionHandler(ActionsService service, ILogger<ObsActionHandler> log)
    {
        _service = service;
        _log = log;
        _cts = new CancellationTokenSource();
        _ = RunConnectionLoopAsync(_cts.Token);
    }

    // Адрес и пароль меняются из потока WebSocket панели, а читаются из цикла подключения: доступ только под замком.
    private readonly object _cfgLock = new();

    public void Configure(string? url, string? password)
    {
        lock (_cfgLock)
        {
            if (!string.IsNullOrWhiteSpace(url)) _url = url;
            if (password is not null) _password = password;
        }
        // Переподключаемся с новыми параметрами
        _ = ReconnectAsync();
    }

    private string CurrentUrl() { lock (_cfgLock) return _url; }
    private string CurrentPassword() { lock (_cfgLock) return _password; }

    private async Task ReconnectAsync()
    {
        var ws = _ws;
        try
        {
            if (ws is not null)
                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "reconnect", CancellationToken.None);
        }
        catch { /* сокет мог уже закрыться: цикл подключения переподключится сам */ }
    }

    private async Task RunConnectionLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            // Локальная ссылка: поле _ws могут обнулить из другого потока, а этот сокет принадлежит текущему проходу цикла
            var ws = new ClientWebSocket();
            _ws = ws;
            try
            {
                var url = CurrentUrl();
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));

                await ws.ConnectAsync(new Uri(url), timeoutCts.Token);
                _log.LogInformation("Подключено к OBS Studio ({Url})", url);

                await HandleSessionAsync(ws, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // OBS не запущен или недоступен — повторяем попытку через 5 секунд
            }
            finally
            {
                SetConnected(false);
                ws.Dispose();
                if (ReferenceEquals(_ws, ws)) _ws = null;
            }

            try { await Task.Delay(5000, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task HandleSessionAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];

        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var ms = new MemoryStream();
            WebSocketReceiveResult res;
            do
            {
                res = await ws.ReceiveAsync(buffer, ct);
                if (res.MessageType == WebSocketMessageType.Close) return;
                ms.Write(buffer, 0, res.Count);
            } while (!res.EndOfMessage);

            var json = Encoding.UTF8.GetString(ms.ToArray());
            await ProcessObsMessageAsync(ws, json, ct);
        }
    }

    private async Task ProcessObsMessageAsync(ClientWebSocket ws, string json, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("op", out var opEl)) return;
        var op = opEl.GetInt32();

        switch (op)
        {
            case 0: // Hello
                await HandleHelloAsync(ws, root, ct);
                break;

            case 2: // Identified
                SetConnected(true);
                await QueryInitialStateAsync(ws, ct);
                break;

            case 5: // Event
                HandleEvent(root);
                break;

            case 7: // RequestResponse
                HandleResponse(root);
                break;
        }
    }

    private async Task HandleHelloAsync(ClientWebSocket ws, JsonElement root, CancellationToken ct)
    {
        string? authResponse = null;
        if (root.TryGetProperty("d", out var d) && d.TryGetProperty("authentication", out var auth))
        {
            var challenge = auth.GetProperty("challenge").GetString() ?? "";
            var salt = auth.GetProperty("salt").GetString() ?? "";
            authResponse = GenerateAuthResponse(CurrentPassword(), salt, challenge);
        }

        var identify = new
        {
            op = 1,
            d = new
            {
                rpcVersion = 1,
                authentication = authResponse,
                eventSubscriptions = 33 // General | Scenes | Outputs
            }
        };

        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(identify));
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }

    private static string GenerateAuthResponse(string password, string salt, string challenge)
    {
        using var sha = SHA256.Create();
        var secretHash = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(password + salt)));
        return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(secretHash + challenge)));
    }

    private async Task QueryInitialStateAsync(ClientWebSocket ws, CancellationToken ct)
    {
        await SendRequestAsync(ws, "GetSceneList", "req_scenes", null, ct);
        await SendRequestAsync(ws, "GetStreamStatus", "req_stream", null, ct);
        await SendRequestAsync(ws, "GetRecordStatus", "req_record", null, ct);
    }

    private async Task SendRequestAsync(ClientWebSocket ws, string requestType, string requestId, object? requestData, CancellationToken ct)
    {
        var req = new
        {
            op = 6,
            d = new
            {
                requestType,
                requestId,
                requestData
            }
        };
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(req));
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }

    private void HandleResponse(JsonElement root)
    {
        if (!root.TryGetProperty("d", out var d)) return;
        var reqType = d.TryGetProperty("requestType", out var rt) ? rt.GetString() : null;
        if (!d.TryGetProperty("responseData", out var data)) return;

        switch (reqType)
        {
            case "GetSceneList":
                if (data.TryGetProperty("currentProgramSceneName", out var cur))
                    _currentScene = cur.GetString();
                if (data.TryGetProperty("scenes", out var scenesArr))
                {
                    _scenes = scenesArr.EnumerateArray()
                        .Select(s => s.TryGetProperty("sceneName", out var sn) ? sn.GetString() ?? "" : "")
                        .Where(s => !string.IsNullOrEmpty(s))
                        .ToList();
                }
                UpdateServiceState();
                break;

            case "GetStreamStatus":
                if (data.TryGetProperty("outputActive", out var sa))
                    _streaming = sa.GetBoolean();
                UpdateServiceState();
                break;

            case "GetRecordStatus":
                if (data.TryGetProperty("outputActive", out var ra))
                    _recording = ra.GetBoolean();
                UpdateServiceState();
                break;
        }
    }

    private void HandleEvent(JsonElement root)
    {
        if (!root.TryGetProperty("d", out var d)) return;
        var eventType = d.TryGetProperty("eventType", out var et) ? et.GetString() : null;
        if (!d.TryGetProperty("eventData", out var data)) return;

        switch (eventType)
        {
            case "CurrentProgramSceneChanged":
                if (data.TryGetProperty("sceneName", out var sn))
                    _currentScene = sn.GetString();
                UpdateServiceState();
                break;

            case "StreamStateChanged":
                if (data.TryGetProperty("outputActive", out var sa))
                    _streaming = sa.GetBoolean();
                UpdateServiceState();
                break;

            case "RecordStateChanged":
                if (data.TryGetProperty("outputActive", out var ra))
                    _recording = ra.GetBoolean();
                UpdateServiceState();
                break;

            case "SceneListChanged":
                if (data.TryGetProperty("scenes", out var scArr))
                {
                    _scenes = scArr.EnumerateArray()
                        .Select(s => s.TryGetProperty("sceneName", out var name) ? name.GetString() ?? "" : "")
                        .Where(s => !string.IsNullOrEmpty(s))
                        .ToList();
                }
                UpdateServiceState();
                break;
        }
    }

    private void SetConnected(bool connected)
    {
        _connected = connected;
        if (!connected)
        {
            _streaming = false;
            _recording = false;
            _currentScene = null;
        }
        UpdateServiceState();
    }

    private void UpdateServiceState()
    {
        _service.UpdateObsState(new ObsState(_connected, _streaming, _recording, _currentScene, _scenes.ToList()));
    }

    public async Task<ActionResult> ExecuteAsync(string actionType, IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default)
    {
        // Одна ссылка на весь вызов: поле _ws может обнулиться между проверкой и отправкой
        var ws = _ws;
        if (ws is null || ws.State != WebSocketState.Open || !_connected)
            return new ActionResult(false, "OBS Studio не подключен");

        try
        {
            switch (actionType)
            {
                case "obs.scene":
                {
                    if (!parameters.TryGetValue("scene", out var scene) || string.IsNullOrWhiteSpace(scene))
                        return new ActionResult(false, "Не указана сцена");

                    await SendRequestAsync(ws, "SetCurrentProgramScene", Guid.NewGuid().ToString("N"), new { sceneName = scene }, ct);
                    _currentScene = scene;
                    UpdateServiceState();
                    return new ActionResult(true);
                }

                case "obs.stream_toggle":
                    await SendRequestAsync(ws, "ToggleStream", Guid.NewGuid().ToString("N"), null, ct);
                    return new ActionResult(true);

                case "obs.record_toggle":
                    await SendRequestAsync(ws, "ToggleRecord", Guid.NewGuid().ToString("N"), null, ct);
                    return new ActionResult(true);

                case "obs.record_pause":
                    await SendRequestAsync(ws, "ToggleRecordPause", Guid.NewGuid().ToString("N"), null, ct);
                    return new ActionResult(true);

                case "obs.mute_source":
                {
                    if (!parameters.TryGetValue("inputName", out var input) || string.IsNullOrWhiteSpace(input))
                        return new ActionResult(false, "Не указано имя источника");

                    await SendRequestAsync(ws, "ToggleInputMute", Guid.NewGuid().ToString("N"), new { inputName = input }, ct);
                    return new ActionResult(true);
                }

                default:
                    return new ActionResult(false, $"Неизвестное OBS-действие: {actionType}");
            }
        }
        catch (Exception ex)
        {
            return new ActionResult(false, ex.Message);
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _ws?.Dispose();
    }
}
