using System.Collections.Concurrent;
using System.Text.Json;
using DeckPanel.Core.Alerts;
using DeckPanel.Core.Models;
using DeckPanel.Core.Pairing;
using DeckPanel.Core.Protocol;
using DeckPanel.Core.State;

namespace DeckPanel.Agent.Server;

/// <summary>
/// Озвучка Ирины и предупреждения на планшете: Ирина присылает готовый WAV (`/api/widget/speak`) или текст предупреждения
/// (`/api/widget/alert`) с токеном устройства, агент передаёт их планшетам, подписавшимся на поток speech.
/// </summary>
internal static class SpeechApi
{
    public static void Map(WebApplication app)
    {
        var state = app.Services.GetRequiredService<AgentState>();
        var pairing = app.Services.GetRequiredService<PairingService>();
        var hub = app.Services.GetRequiredService<WsHub>();
        var alerts = app.Services.GetRequiredService<AlertService>();
        var assistant = app.Services.GetRequiredService<DeckPanel.Core.Assistant.AssistantLog>();
        var store = new SpeechStore();

        bool Authorized(HttpContext ctx)
        {
            var header = ctx.Request.Headers.Authorization.ToString();
            var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..].Trim() : null;
            return pairing.Validate(state.Config, token) is not null;
        }

        app.MapPost("/api/widget/speak", async (HttpContext ctx) =>
        {
            if (!Authorized(ctx)) return Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
            using var buffer = new MemoryStream();
            var chunk = new byte[16384];
            int read;
            while ((read = await ctx.Request.Body.ReadAsync(chunk)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > SpeechStore.MaxBytes) return Results.Json(new { error = "too_large" }, statusCode: StatusCodes.Status413PayloadTooLarge);
            }
            var data = buffer.ToArray();
            if (!SpeechStore.LooksLikeWav(data)) return Results.Json(new { error = "bad_request", message = "Нужен WAV" }, statusCode: StatusCodes.Status400BadRequest);
            var text = Uri.UnescapeDataString(ctx.Request.Headers["X-Text"].ToString());
            var id = store.Add(data);
            var delivered = hub.BroadcastEvent(new SpeechMessage(id, text.Length > 300 ? text[..300] : text, $"/api/speech/{id}.wav"), needsAudio: true);
            return Results.Json(new { ok = true, delivered });
        });

        app.MapGet("/api/speech/{file}", (HttpContext ctx, string file) =>
        {
            // Идентификатор случайный и живёт минуты; адрес знает только тот, кому его прислал агент
            var id = file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
            var data = store.Get(id);
            if (data is null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.File(data, "audio/wav", enableRangeProcessing: true);
        });

        // Ирина сообщает о себе: «пульс» с описанием состояния и события разговора (услышала, ответила, выполнила команду, ошибка)
        app.MapPost("/api/widget/assistant", async (HttpContext ctx) =>
        {
            if (!Authorized(ctx)) return Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
            JsonElement body;
            try { using var doc = await JsonDocument.ParseAsync(ctx.Request.Body); body = doc.RootElement.Clone(); }
            catch (JsonException) { return Results.Json(new { error = "bad_request" }, statusCode: StatusCodes.Status400BadRequest); }
            if (body.ValueKind != JsonValueKind.Object) return Results.Json(new { error = "bad_request" }, statusCode: StatusCodes.Status400BadRequest);
            if (body.TryGetProperty("beat", out var beat) && beat.ValueKind == JsonValueKind.Object)
            {
                var info = beat.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.ToString());
                assistant.Beat(info);
                return Results.Json(new { ok = true });
            }
            var kind = body.TryGetProperty("event", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
            var text = body.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            return assistant.Add(kind ?? "", text ?? "")
                ? Results.Json(new { ok = true })
                : Results.Json(new { error = "bad_request", message = "Нужны event (heard, said, command, error, status) и text" }, statusCode: StatusCodes.Status400BadRequest);
        });

        app.MapPost("/api/widget/alert/ack", (HttpContext ctx) =>
        {
            if (!Authorized(ctx)) return Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
            alerts.Acknowledge();
            return Results.Json(new { ok = true });
        });

        app.MapPost("/api/widget/alert", async (HttpContext ctx) =>
        {
            if (!Authorized(ctx)) return Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
            JsonElement body;
            try { using var doc = await JsonDocument.ParseAsync(ctx.Request.Body); body = doc.RootElement.Clone(); }
            catch (JsonException) { return Results.Json(new { error = "bad_request" }, statusCode: StatusCodes.Status400BadRequest); }
            string Field(string name) => body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
            var level = Field("level");
            var item = alerts.Raise(AlertLevels.IsValid(level) ? level : AlertLevels.Info, Field("title"), Field("text"));
            return item is null
                ? Results.Json(new { error = "bad_request", message = "Нужны title или text" }, statusCode: StatusCodes.Status400BadRequest)
                : Results.Json(new { ok = true, id = item.Id });
        });
    }
}
