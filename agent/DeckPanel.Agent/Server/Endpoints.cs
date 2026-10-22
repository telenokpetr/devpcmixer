using System.Net;
using DeckPanel.Core.Security;
using DeckPanel.Core.State;

namespace DeckPanel.Agent.Server;

internal static class Endpoints
{
    public static void MapAgentEndpoints(this WebApplication app)
    {
        var state = app.Services.GetRequiredService<AgentState>();
        var hub = app.Services.GetRequiredService<WsHub>();
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("DeckPanel.Security");

        // Защита от запросов по указанию постороннего сайта. Проверяется каждый запрос, включая статику.
        app.Use(async (ctx, next) =>
        {
            var host = ctx.Request.Headers.Host.ToString();
            if (!RequestGuard.IsHostAllowed(host, Environment.MachineName, state.Config.Security.AllowedHosts))
            {
                log.LogWarning("Отклонён запрос с недопустимым Host «{Host}» от {Remote}", host, ctx.Connection.RemoteIpAddress);
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsync("Недопустимый Host. Откройте панель по IP-адресу, localhost или имени ПК. Другие имена добавляются в security.allowedHosts конфига.");
                return;
            }

            // Origin присылают браузеры. WebSocket на другой Origin это попытка использовать панель с чужого сайта.
            var origin = ctx.Request.Headers.Origin.ToString();
            if (ctx.WebSockets.IsWebSocketRequest && !RequestGuard.IsOriginAllowed(origin, host))
            {
                log.LogWarning("Отклонено WebSocket-соединение с чужим Origin «{Origin}» (Host «{Host}») от {Remote}",
                    origin, host, ctx.Connection.RemoteIpAddress);
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next();
        });

        // Информация об агенте без секретов. Панель использует её для проверки адреса.
        app.MapGet("/api/info", () => Results.Json(new
        {
            name = state.Config.AgentName,
            version = state.Version,
            port = state.Config.Port,
            product = "deckpanel",
        }));

        WidgetApi.Map(app);
        RadioStream.Map(app);
        SpeechApi.Map(app);

        app.Map("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsync("WebSocket endpoint");
                return;
            }
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            var remote = ctx.Connection.RemoteIpAddress ?? IPAddress.Loopback;
            await hub.HandleAsync(socket, remote, ctx.RequestAborted);
        });

        // Собранная панель из wwwroot. Если её нет, показываем подсказку.
        if (Directory.Exists(app.Environment.WebRootPath))
        {
            app.UseDefaultFiles();
            app.UseStaticFiles(new StaticFileOptions
            {
                OnPrepareResponse = context =>
                {
                    // Home Screen clients must revalidate the entry document after an upgrade.
                    if (context.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || context.File.Name == "saver-settings.js")
                        context.Context.Response.Headers.CacheControl = "no-cache";
                },
            });
            // SPA fallback: любые пути без расширения отдают index.html
            app.MapFallbackToFile("index.html");
        }
        else
        {
            app.MapGet("/", () => Results.Text(
                "DeckPanel Agent работает. Панель не собрана: выполните `npm run build` в папке panel.",
                "text/plain; charset=utf-8"));
        }
    }
}
