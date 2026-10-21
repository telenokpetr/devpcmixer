using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace DeckPanel.Agent.Server;

// Fixed public station only: no user-controlled URL, recording or transcoding.
// Local HTTP also avoids external TLS certificate compatibility problems on iOS 9.
internal static class RadioStream
{
    internal const string Source = "https://nfw.ria.ru/flv/audio.aspx?ID=68862011&type=mp3";
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(12),
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
    }) { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly SemaphoreSlim Listeners = new(8);

    public static void Map(WebApplication app) => app.MapGet("/api/radio/sputnik", async ctx =>
    {
        var origin = ctx.Request.Headers.Origin.ToString();
        if (!DeckPanel.Core.Security.RequestGuard.IsOriginAllowed(origin, ctx.Request.Host.Value))
        { ctx.Response.StatusCode = 403; return; }
        if (!await Listeners.WaitAsync(0, ctx.RequestAborted))
        { ctx.Response.StatusCode = 429; return; }
        try { await Relay(ctx, Client); }
        finally { Listeners.Release(); }
    });

    internal static async Task Relay(HttpContext ctx, HttpClient client)
    {
        try
        {
            using var headerTimeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            headerTimeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var response = await client.GetAsync(Source, HttpCompletionOption.ResponseHeadersRead, headerTimeout.Token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != "audio/mpeg")
            { ctx.Response.StatusCode = 502; return; }
            ctx.Response.ContentType = "audio/mpeg";
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            ctx.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            using var stream = await response.Content.ReadAsStreamAsync(ctx.RequestAborted);
            var buffer = new byte[8192];
            while (!ctx.RequestAborted.IsCancellationRequested)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
                idle.CancelAfter(TimeSpan.FromSeconds(20));
                var count = await stream.ReadAsync(buffer, idle.Token);
                if (count == 0) break;
                await ctx.Response.Body.WriteAsync(buffer.AsMemory(0, count), idle.Token);
                await ctx.Response.Body.FlushAsync(idle.Token);
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
        {
            if (ctx.Response.HasStarted) ctx.Abort();
            else if (!ctx.RequestAborted.IsCancellationRequested) ctx.Response.StatusCode = 502;
        }
    }
}
