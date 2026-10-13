using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Pairing;
using DeckPanel.Core.Protocol;
using DeckPanel.Core.State;

namespace DeckPanel.Agent.Server;

/// <summary>Все WebSocket-сессии панелей: приём команд, рассылка состояния.</summary>
public sealed class WsHub
{
    private readonly AgentState _state;
    private readonly PairingService _pairing;
    private readonly MetricsService _metrics;
    private readonly ILogger<WsHub> _log;
    private readonly ConcurrentDictionary<Guid, WsSession> _sessions = new();

    public WsHub(AgentState state, PairingService pairing, MetricsService metrics, ILogger<WsHub> log)
    {
        _state = state;
        _pairing = pairing;
        _metrics = metrics;
        _log = log;
        _state.Changed += s => _ = BroadcastAsync(s);
        _metrics.Sampled += OnMetricsSampled;
    }

    private void OnMetricsSampled(MetricsSample sample) =>
        _ = BroadcastToStreamAsync(Streams.Metrics, new MetricsMessage(sample.Timestamp, sample.Values, sample.CoreLoads));

    public int SessionCount => _sessions.Count;

    public async Task HandleAsync(WebSocket socket, IPAddress remote, CancellationToken ct)
    {
        var session = new WsSession(socket, remote);
        _sessions[session.Id] = session;
        _log.LogInformation("Панель подключилась: {Remote} ({Id})", remote, session.Id);

        var buffer = new byte[64 * 1024];
        try
        {
            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var text = await ReceiveTextAsync(socket, buffer, ct);
                if (text is null) break;
                await DispatchAsync(session, text, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException ex) { _log.LogDebug("WebSocket закрыт: {Message}", ex.Message); }
        catch (Exception ex) { _log.LogError(ex, "Ошибка сессии {Id}", session.Id); }
        finally
        {
            _sessions.TryRemove(session.Id, out _);
            if (session.RemoveStream(Streams.Metrics)) _metrics.Unsubscribe();
            _log.LogInformation("Панель отключилась: {Remote} ({Id})", remote, session.Id);
            if (socket.State == WebSocketState.Open)
            {
                try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); }
                catch { /* сокет уже мог закрыться */ }
            }
        }
    }

    private async Task DispatchAsync(WsSession s, string text, CancellationToken ct)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text); }
        catch (JsonException)
        {
            await s.SendAsync(new ErrorMessage("bad_json", "Не удалось разобрать JSON"), ct);
            return;
        }

        using (doc)
        {
            var root = doc.RootElement;
            var type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            var id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;

            switch (type)
            {
                case MessageTypes.Ping:
                    await s.SendAsync(new PongMessage(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ct);
                    return;

                case MessageTypes.Hello:
                    await HandleHelloAsync(s, root, ct);
                    return;

                case MessageTypes.Pair:
                    await HandlePairAsync(s, root, id, ct);
                    return;
            }

            if (!s.Authenticated)
            {
                await s.SendAsync(new ErrorMessage("unauthorized", "Сначала выполните сопряжение (pair)", id), ct);
                return;
            }

            switch (type)
            {
                case MessageTypes.GetSnapshot:
                    await s.SendAsync(_state.Snapshot(), ct);
                    break;

                case MessageTypes.SetPage:
                {
                    var pageId = root.TryGetProperty("pageId", out var p) ? p.GetString() : null;
                    if (pageId is null || !_state.SetPage(pageId))
                        await s.SendAsync(new ErrorMessage("not_found", "Страница не найдена", id), ct);
                    break;
                }

                case MessageTypes.SetProfile:
                {
                    var profileId = root.TryGetProperty("profileId", out var p) ? p.GetString() : null;
                    if (profileId is null || !_state.SetProfile(profileId))
                        await s.SendAsync(new ErrorMessage("not_found", "Профиль не найден", id), ct);
                    break;
                }

                case MessageTypes.Subscribe:
                case MessageTypes.Unsubscribe:
                    await HandleSubscriptionAsync(s, root, type == MessageTypes.Subscribe, id, ct);
                    break;

                default:
                    await s.SendAsync(new ErrorMessage("unknown_type", $"Неизвестный тип сообщения: {type}", id), ct);
                    break;
            }
        }
    }

    private async Task HandleSubscriptionAsync(WsSession s, JsonElement root, bool subscribe, string? id, CancellationToken ct)
    {
        if (!root.TryGetProperty("streams", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            await s.SendAsync(new ErrorMessage("bad_request", "Нужно поле streams: массив имён потоков", id), ct);
            return;
        }

        foreach (var el in arr.EnumerateArray())
        {
            var name = el.GetString();
            if (name != Streams.Metrics)
            {
                await s.SendAsync(new ErrorMessage("unknown_stream", $"Неизвестный поток: {name}", id), ct);
                continue;
            }

            if (subscribe)
            {
                if (!s.AddStream(Streams.Metrics)) continue; // уже подписан
                _metrics.Subscribe();
                // Первый замер может занять секунды. Не блокируем цикл приёма: ping и другие команды должны отвечать сразу.
                _ = SendMetricsInfoAsync(s, ct);
            }
            else if (s.RemoveStream(Streams.Metrics))
            {
                _metrics.Unsubscribe();
            }
        }
    }

    private async Task SendMetricsInfoAsync(WsSession s, CancellationToken ct)
    {
        try
        {
            var first = await _metrics.WaitForSampleAsync(TimeSpan.FromSeconds(8), ct);
            if (!s.HasStream(Streams.Metrics)) return; // успели отписаться
            await s.SendAsync(new MetricsInfoMessage(_metrics.Info, BuildCatalog(_metrics.Info), _metrics.Warnings), ct);
            if (first is not null)
                await s.SendAsync(new MetricsMessage(first.Timestamp, first.Values, first.CoreLoads), ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _log.LogDebug("metrics_info не отправлен в {Id}: {Message}", s.Id, ex.Message); }
    }

    internal static IReadOnlyList<MetricDef> BuildCatalog(HardwareInfo info) =>
        MetricCatalog.Fixed.Concat(info.Drives.Select(d => MetricCatalog.DiskUsed(d.Letter))).ToList();

    private async Task HandleHelloAsync(WsSession s, JsonElement root, CancellationToken ct)
    {
        s.ClientName = root.TryGetProperty("clientName", out var n) ? n.GetString() ?? "" : "";
        var token = root.TryGetProperty("token", out var tk) ? tk.GetString() : null;

        if (IPAddress.IsLoopback(s.Remote))
        {
            // Панель на самом ПК доверенная: сопряжение не требуется.
            s.Authenticated = true;
            s.DeviceId = "local";
        }
        else if (_pairing.Validate(_state.Config, token) is { } device)
        {
            s.Authenticated = true;
            s.DeviceId = device.Id;
            _state.Persist(); // обновили LastSeen
        }

        var agent = new AgentInfo(_state.Config.AgentName, _state.Version, _state.Config.Port);
        await s.SendAsync(new WelcomeMessage(agent, s.Authenticated, s.DeviceId), ct);
        if (s.Authenticated)
            await s.SendAsync(_state.Snapshot(), ct);
    }

    private async Task HandlePairAsync(WsSession s, JsonElement root, string? id, CancellationToken ct)
    {
        var pin = root.TryGetProperty("pin", out var p) ? p.GetString() ?? "" : "";
        var name = root.TryGetProperty("clientName", out var n) ? n.GetString() ?? s.ClientName : s.ClientName;

        var result = _pairing.TryPair(_state.Config, pin, name);
        if (!result.Success)
        {
            _log.LogWarning("Неудачное сопряжение с {Remote}: {Code}", s.Remote, result.ErrorCode);
            await s.SendAsync(new ErrorMessage(result.ErrorCode!, result.ErrorMessage!, id), ct);
            return;
        }

        _state.Persist();
        s.Authenticated = true;
        s.DeviceId = result.Device!.Id;
        _log.LogInformation("Сопряжена панель «{Name}» с {Remote}", result.Device.Name, s.Remote);
        await s.SendAsync(new PairedMessage(result.Token!, result.Device.Id), ct);
        await s.SendAsync(_state.Snapshot(), ct);
    }

    public async Task BroadcastAsync<T>(T message)
    {
        var json = ProtocolJson.Serialize(message);
        foreach (var s in _sessions.Values)
        {
            if (!s.Authenticated) continue;
            try { await s.SendRawAsync(json, CancellationToken.None); }
            catch (Exception ex) { _log.LogDebug("Не удалось отправить в {Id}: {Message}", s.Id, ex.Message); }
        }
    }

    public async Task BroadcastToStreamAsync<T>(string stream, T message)
    {
        var json = ProtocolJson.Serialize(message);
        foreach (var s in _sessions.Values)
        {
            if (!s.Authenticated || !s.HasStream(stream)) continue;
            try { await s.SendRawAsync(json, CancellationToken.None); }
            catch (Exception ex) { _log.LogDebug("Не удалось отправить в {Id}: {Message}", s.Id, ex.Message); }
        }
    }

    private static async Task<string?> ReceiveTextAsync(WebSocket socket, byte[] buffer, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) break;
            if (ms.Length > 1024 * 1024) throw new WebSocketException("Сообщение больше 1 МБ");
        }
        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }
}

public sealed class WsSession
{
    private readonly WebSocket _socket;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public Guid Id { get; } = Guid.NewGuid();
    public IPAddress Remote { get; }
    public bool Authenticated { get; set; }
    public string? DeviceId { get; set; }
    public string ClientName { get; set; } = "";

    private readonly HashSet<string> _streams = new();

    /// <summary>Подписки читаются из потока рассылки и меняются из цикла приёма, поэтому доступ под замком.</summary>
    public bool AddStream(string name) { lock (_streams) return _streams.Add(name); }
    public bool RemoveStream(string name) { lock (_streams) return _streams.Remove(name); }
    public bool HasStream(string name) { lock (_streams) return _streams.Contains(name); }

    public WsSession(WebSocket socket, IPAddress remote)
    {
        _socket = socket;
        Remote = remote;
    }

    public Task SendAsync<T>(T message, CancellationToken ct) => SendRawAsync(ProtocolJson.Serialize(message), ct);

    public async Task SendRawAsync(string json, CancellationToken ct)
    {
        if (_socket.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(json);
        await _sendLock.WaitAsync(ct);
        try { await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct); }
        finally { _sendLock.Release(); }
    }
}
