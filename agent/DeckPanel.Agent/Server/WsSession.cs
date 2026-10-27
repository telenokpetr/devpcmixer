using System.Net;
using System.Net.WebSockets;
using System.Text;
using DeckPanel.Core.Protocol;

namespace DeckPanel.Agent.Server;

public sealed class WsSession
{
    private readonly WebSocket _socket;
    private readonly TimeSpan _sendTimeout;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly HashSet<string> _streams = new();
    private readonly object _latestSync = new();
    private readonly Dictionary<string, string> _latest = new();
    private readonly LinkedList<string> _latestOrder = new();
    private readonly Dictionary<string, LinkedListNode<string>> _latestNodes = new();
    private bool _sendingLatest;

    public Guid Id { get; } = Guid.NewGuid();
    public IPAddress Remote { get; }
    public bool Authenticated { get; set; }
    /// <summary>Планшет сообщил, что звук на нём разрешён и играет: только таким отправляется озвучка Ирины.</summary>
    public volatile bool SpeechReady;
    public string? DeviceId { get; set; }
    public string ClientName { get; set; } = "";
    internal int PendingLatestCount { get { lock (_latestSync) return _latest.Count; } }

    public WsSession(WebSocket socket, IPAddress remote, TimeSpan? sendTimeout = null)
    {
        _socket = socket;
        Remote = remote;
        _sendTimeout = sendTimeout ?? TimeSpan.FromSeconds(5);
    }

    public bool AddStream(string name) { lock (_streams) return _streams.Add(name); }
    public bool RemoveStream(string name) { lock (_streams) return _streams.Remove(name); }
    public bool HasStream(string name) { lock (_streams) return _streams.Contains(name); }

    // Each client has its own writer and at most one pending value per state/stream.
    // Slow clients must not hold up other devices or build a backlog of obsolete peaks.
    public void QueueLatest(string key, string json)
    {
        if (_socket.State != WebSocketState.Open) return;
        lock (_latestSync)
        {
            // Keep the order of the latest messages, including related snapshot/state updates.
            if (_latestNodes.Remove(key, out var previous)) _latestOrder.Remove(previous);
            _latestNodes[key] = _latestOrder.AddLast(key);
            _latest[key] = json;
            if (_sendingLatest) return;
            _sendingLatest = true;
        }
        _ = SendLatestLoopAsync();
    }

    private async Task SendLatestLoopAsync()
    {
        try
        {
            while (true)
            {
                string key, json;
                lock (_latestSync)
                {
                    if (_latestOrder.Count == 0) { _sendingLatest = false; return; }
                    key = _latestOrder.First!.Value;
                    _latestOrder.RemoveFirst(); _latestNodes.Remove(key);
                    json = _latest[key];
                    _latest.Remove(key);
                }
                if (key.StartsWith("stream:", StringComparison.Ordinal) && !HasStream(key[7..])) continue;
                await SendRawAsync(json, CancellationToken.None);
            }
        }
        catch (Exception)
        {
            // Aborting releases a blocked receive and lets the client reconnect cleanly.
            _socket.Abort();
            lock (_latestSync) { _latest.Clear(); _latestOrder.Clear(); _latestNodes.Clear(); _sendingLatest = false; }
        }
    }

    public Task SendAsync<T>(T message, CancellationToken ct) => SendRawAsync(ProtocolJson.Serialize(message), ct);

    public async Task SendRawAsync(string json, CancellationToken ct)
    {
        if (_socket.State != WebSocketState.Open) return;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_sendTimeout);
        var entered = false;
        try
        {
            await _sendLock.WaitAsync(deadline.Token);
            entered = true;
            if (_socket.State != WebSocketState.Open) return;
            var send = _socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(json)), WebSocketMessageType.Text, true, deadline.Token);
            await send.WaitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            _socket.Abort();
            throw;
        }
        finally { if (entered) _sendLock.Release(); }
    }
}
