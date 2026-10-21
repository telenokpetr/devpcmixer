using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace DeckPanel.Agent.Server;

// Fixed list of public stations only: no user-controlled URL, recording or transcoding.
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

    // Идентификатор станции -> поток; проверены на доступность, адрес пользователь задать не может
    internal static readonly IReadOnlyDictionary<string, string> Stations = new Dictionary<string, string>
    {
        ["sputnik"] = Source,
        ["record"] = "https://radiorecord.hostingradio.ru/rr_main96.aacp",
        ["russian"] = "https://rusradio.hostingradio.ru/rusradio96.aacp",
        ["europa"] = "https://ep128.hostingradio.ru:8030/ep128",
        ["retro"] = "https://retroserver.streamr.ru:8043/retro256.mp3",
        ["dfm"] = "https://dfm.hostingradio.ru/dfm96.aacp",
        ["maximum"] = "https://maximum.hostingradio.ru/maximum96.aacp",
        ["hitfm"] = "https://hitfm.hostingradio.ru/hitfm96.aacp",
        ["dorozhnoe"] = "https://dorognoe.hostingradio.ru:8000/radio",
        ["chanson"] = "https://chanson.hostingradio.ru:8041/chanson128.mp3",
        ["nashe"] = "https://nashe1.hostingradio.ru/nashe-128.mp3",
    };

    public static void Map(WebApplication app) => app.MapGet("/api/radio/{station}", async (HttpContext ctx, string station) =>
    {
        if (!Stations.TryGetValue(station, out var source)) { ctx.Response.StatusCode = 404; return; }
        var origin = ctx.Request.Headers.Origin.ToString();
        if (!DeckPanel.Core.Security.RequestGuard.IsOriginAllowed(origin, ctx.Request.Host.Value))
        { ctx.Response.StatusCode = 403; return; }
        if (!await Listeners.WaitAsync(0, ctx.RequestAborted))
        { ctx.Response.StatusCode = 429; return; }
        try { await Relay(ctx, Client, source); }
        finally { Listeners.Release(); }
    });

    internal static async Task Relay(HttpContext ctx, HttpClient client, string source = Source)
    {
        try
        {
            using var headerTimeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            headerTimeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var response = await client.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, headerTimeout.Token);
            var type = response.Content.Headers.ContentType?.MediaType;
            if (!response.IsSuccessStatusCode || type is not ("audio/mpeg" or "audio/aac" or "audio/aacp"))
            { ctx.Response.StatusCode = 502; return; }
            ctx.Response.ContentType = type;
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
            if (ctx.Response.HasStarted) { try { ctx.Abort(); } catch (ObjectDisposedException) { /* соединение уже закрыто */ } }
            else if (!ctx.RequestAborted.IsCancellationRequested) ctx.Response.StatusCode = 502;
        }
    }
}
