using System.Net;
using System.Net.WebSockets;
using System.Text;
using DeckPanel.Agent.Server;

namespace DeckPanel.Tests;

public class WsSessionTests
{
    [Fact]
    public async Task SlowClientDoesNotBlockAnotherClient_AndOnlyNewestPeaksAreQueued()
    {
        using var slow = new TestSocket(block: true);
        using var fast = new TestSocket(block: false);
        var slowSession = new WsSession(slow, IPAddress.Loopback);
        var fastSession = new WsSession(fast, IPAddress.Loopback);
        slowSession.AddStream("vu"); slowSession.AddStream("metrics");
        slowSession.QueueLatest("stream:vu", "first");
        await slow.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        for (var i = 0; i < 200; i++) slowSession.QueueLatest("stream:vu", "peak:" + i);
        slowSession.QueueLatest("stream:metrics", "metrics");
        Assert.Equal(2, slowSession.PendingLatestCount);

        fastSession.QueueLatest("state:mixer", "fresh");
        await fast.FirstSent.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(new[] { "fresh" }, fast.Messages);
        Assert.Empty(slow.Messages);

        slow.Release.TrySetResult(true);
        await WaitFor(() => slow.Messages.Count == 3);
        Assert.Equal(new[] { "first", "peak:199", "metrics" }, slow.Messages);
        Assert.Equal(1, slow.MaxConcurrentSends);
        Assert.Equal(0, slowSession.PendingLatestCount);
    }

    [Fact]
    public async Task UnsubscribedQueuedStreamIsDiscarded()
    {
        using var socket = new TestSocket(block: true);
        var session = new WsSession(socket, IPAddress.Loopback);
        session.AddStream("vu");
        session.QueueLatest("stream:vu", "in-flight");
        await socket.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        session.QueueLatest("stream:vu", "obsolete");
        session.RemoveStream("vu");
        socket.Release.TrySetResult(true);
        await socket.FirstSent.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await WaitFor(() => session.PendingLatestCount == 0);
        Assert.Equal(new[] { "in-flight" }, socket.Messages);
    }

    [Fact]
    public async Task ReplacedStateKeepsItsLatestChronologicalPosition()
    {
        using var socket = new TestSocket(block: true);
        var session = new WsSession(socket, IPAddress.Loopback);
        session.QueueLatest("state:block", "first");
        await socket.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        session.QueueLatest("state:layout", "old-page");
        session.QueueLatest("state:snapshot", "new-pages");
        session.QueueLatest("state:layout", "new-page");
        socket.Release.TrySetResult(true);
        await WaitFor(() => socket.Messages.Count == 3);
        Assert.Equal(new[] { "first", "new-pages", "new-page" }, socket.Messages);
    }

    [Fact]
    public async Task FrozenSocketHasBoundedSendTime_EvenIfItIgnoresCancellation()
    {
        using var socket = new TestSocket(block: true, ignoreCancellation: true);
        var session = new WsSession(socket, IPAddress.Loopback, TimeSpan.FromMilliseconds(60));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.SendRawAsync("blocked", CancellationToken.None));
        Assert.Equal(WebSocketState.Aborted, socket.State);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private sealed class TestSocket(bool block, bool ignoreCancellation = false) : WebSocket
    {
        private WebSocketState _state = WebSocketState.Open;
        private readonly List<string> _messages = new();
        private int _sending;
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> FirstSent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<string> Messages { get { lock (_messages) return _messages.ToArray(); } }
        public int MaxConcurrentSends { get; private set; }
        public override WebSocketState State => _state;
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;
        public override void Abort() { _state = WebSocketState.Aborted; Release.TrySetCanceled(); }
        public override void Dispose() { Release.TrySetResult(true); }
        public override Task CloseAsync(WebSocketCloseStatus status, string? text, CancellationToken ct) { _state = WebSocketState.Closed; return Task.CompletedTask; }
        public override Task CloseOutputAsync(WebSocketCloseStatus status, string? text, CancellationToken ct) => CloseAsync(status, text, ct);
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct) => throw new NotSupportedException();
        public override async Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType type, bool end, CancellationToken ct)
        {
            MaxConcurrentSends = Math.Max(MaxConcurrentSends, Interlocked.Increment(ref _sending));
            Started.TrySetResult(true);
            try
            {
                if (block) await Release.Task.WaitAsync(ignoreCancellation ? CancellationToken.None : ct);
                lock (_messages) _messages.Add(Encoding.UTF8.GetString(buffer));
                FirstSent.TrySetResult(true);
            }
            finally { Interlocked.Decrement(ref _sending); }
        }
    }
}
