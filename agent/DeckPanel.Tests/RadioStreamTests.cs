using System.Net;
using DeckPanel.Agent.Server;
using Microsoft.AspNetCore.Http;

namespace DeckPanel.Tests;

public class RadioStreamTests
{
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }

    [Fact]
    public async Task RelaysOnlyFixedStationWithoutTranscodingOrCaching()
    {
        var bytes = new byte[] { 0xff, 0xfb, 0x90, 0x64, 2, 3, 4 };
        using var client = new HttpClient(new Handler((request, _) =>
        {
            Assert.Equal(RadioStream.Source, request.RequestUri!.AbsoluteUri);
            Assert.False(request.Headers.Contains("Range"));
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new("audio/mpeg");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }));
        var ctx = new DefaultHttpContext();
        ctx.Request.QueryString = new("?url=https://example.org/untrusted");
        ctx.Response.Body = new MemoryStream();
        await RadioStream.Relay(ctx, client);
        Assert.Equal("audio/mpeg", ctx.Response.ContentType);
        Assert.Equal("no-store", ctx.Response.Headers.CacheControl);
        Assert.Equal(bytes, ((MemoryStream)ctx.Response.Body).ToArray());
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "text/html")]
    [InlineData(HttpStatusCode.Forbidden, "audio/mpeg")]
    public async Task RejectsUpstreamErrorsAndNonAudio(HttpStatusCode status, string mime)
    {
        using var client = new HttpClient(new Handler((_, _) =>
        {
            var content = new StringContent("not a station"); content.Headers.ContentType = new(mime);
            return Task.FromResult(new HttpResponseMessage(status) { Content = content });
        }));
        var ctx = new DefaultHttpContext(); ctx.Response.Body = new MemoryStream();
        await RadioStream.Relay(ctx, client);
        Assert.Equal(502, ctx.Response.StatusCode);
        Assert.Equal(0, ctx.Response.Body.Length);
    }

    [Fact]
    public async Task ListenerDisconnectCancelsUpstream()
    {
        using var cancel = new CancellationTokenSource();
        var requested = new TaskCompletionSource();
        using var client = new HttpClient(new Handler(async (_, ct) =>
        {
            requested.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new Exception("unreachable");
        }));
        var ctx = new DefaultHttpContext { RequestAborted = cancel.Token };
        var relay = RadioStream.Relay(ctx, client);
        await requested.Task.WaitAsync(TimeSpan.FromSeconds(2));
        cancel.Cancel();
        await relay.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.NotEqual(502, ctx.Response.StatusCode);
    }

    [Fact]
    public async Task RelaysChosenStationAndAcceptsAac()
    {
        using var client = new HttpClient(new Handler((request, _) =>
        {
            Assert.Equal(RadioStream.Stations["record"], request.RequestUri!.AbsoluteUri);
            var content = new ByteArrayContent(new byte[] { 0xff, 0xf1, 1, 2 });
            content.Headers.ContentType = new("audio/aac");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }));
        var ctx = new DefaultHttpContext();
        ctx.Response.Body = new MemoryStream();
        await RadioStream.Relay(ctx, client, RadioStream.Stations["record"]);
        Assert.Equal("audio/aac", ctx.Response.ContentType);
    }

    [Fact]
    public void StationListIsFixedAndSecure()
    {
        Assert.Equal(11, RadioStream.Stations.Count);
        Assert.All(RadioStream.Stations.Values, url => Assert.StartsWith("http", url));
        Assert.False(RadioStream.Stations.ContainsKey("http://example.org"));
    }
}
