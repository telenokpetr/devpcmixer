using System.Text.Json;
using DeckPanel.Core.Actions;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Models;
using DeckPanel.Core.Pairing;
using DeckPanel.Core.State;

namespace DeckPanel.Agent.Server;

/// <summary>
/// Простой HTTP-интерфейс для виджета на рабочем столе Android: подключение по PIN и несколько команд.
/// Виджет не умеет держать WebSocket, поэтому ему нужны обычные запросы. Команды принимает только подключённое устройство
/// с токеном, полученным при подключении; токен тот же, что у панели, и отзывается так же.
/// </summary>
internal static class WidgetApi
{
    private static readonly string[] Commands =
        { "state", "mute_all", "mic_mute", "volume_up", "volume_down", "media_play_pause", "media_next", "media_prev" };

    public static void Map(WebApplication app)
    {
        var state = app.Services.GetRequiredService<AgentState>();
        var pairing = app.Services.GetRequiredService<PairingService>();
        var mixer = app.Services.GetRequiredService<MixerService>();
        var actions = app.Services.GetRequiredService<ActionsService>();

        app.MapPost("/api/widget/pair", async (HttpContext ctx) =>
        {
            var body = await ReadJson(ctx);
            var pin = body?.TryGetProperty("pin", out var p) == true ? p.GetString() ?? "" : "";
            var name = body?.TryGetProperty("name", out var n) == true ? n.GetString() ?? "Виджет Android" : "Виджет Android";
            var result = pairing.TryPair(state.Config, pin, name);
            if (!result.Success)
                return Results.Json(new { error = result.ErrorCode, message = result.ErrorMessage }, statusCode: StatusCodes.Status403Forbidden);
            state.Persist();
            return Results.Json(new { token = result.Token, agent = state.Config.AgentName });
        });

        app.MapPost("/api/widget/command", async (HttpContext ctx) =>
        {
            if (!Authorized(ctx, state, pairing)) return Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
            var body = await ReadJson(ctx);
            var cmd = body?.TryGetProperty("cmd", out var c) == true ? c.GetString() : null;
            if (cmd is null || !Commands.Contains(cmd)) return Results.Json(new { error = "bad_command", commands = Commands }, statusCode: StatusCodes.Status400BadRequest);

            var s = mixer.GetState();
            var device = s.Devices?.FirstOrDefault(d => d.Flow == "render" && d.IsDefault);
            switch (cmd)
            {
                case "mute_all": mixer.SetMuteAll(!s.MuteAll); break;
                case "mic_mute":
                {
                    var mic = s.Channels.FirstOrDefault(x => x.Id == Channels.Microphone);
                    mixer.SetMute(Channels.Microphone, MixNames.Creator, !(mic?.CreatorMuted ?? false));
                    break;
                }
                case "volume_up" or "volume_down":
                    if (device is not null)
                        mixer.SetDeviceVolume(device.Id, Math.Clamp(device.Volume + (cmd == "volume_up" ? 0.05f : -0.05f), 0f, 1f), false);
                    break;
                case "media_play_pause": await actions.ExecuteActionAsync("media.play_pause", new Dictionary<string, string>()); break;
                case "media_next": await actions.ExecuteActionAsync("media.next", new Dictionary<string, string>()); break;
                case "media_prev": await actions.ExecuteActionAsync("media.prev", new Dictionary<string, string>()); break;
            }
            await Task.Delay(250); // микшер применяет команду в своём потоке: даём ему закончить, чтобы ответ показал новое состояние
            return Results.Json(Snapshot(mixer, actions));
        });

        app.MapGet("/api/widget/state", (HttpContext ctx) =>
            Authorized(ctx, state, pairing)
                ? Results.Json(Snapshot(mixer, actions))
                : Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized));
    }

    private static bool Authorized(HttpContext ctx, AgentState state, PairingService pairing)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..].Trim() : null;
        return pairing.Validate(state.Config, token) is not null;
    }

    private static object Snapshot(MixerService mixer, ActionsService actions)
    {
        var s = mixer.GetState();
        var device = s.Devices?.FirstOrDefault(d => d.Flow == "render" && d.IsDefault);
        var mic = s.Channels.FirstOrDefault(x => x.Id == Channels.Microphone);
        return new
        {
            muteAll = s.MuteAll,
            micMuted = mic?.CreatorMuted ?? false,
            volume = (int)Math.Round((device?.Volume ?? 0) * 100),
            muted = device?.Muted ?? false,
            title = actions.Media?.Title,
            playing = actions.Media?.IsPlaying ?? false,
        };
    }

    private static async Task<JsonElement?> ReadJson(HttpContext ctx)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body);
            return doc.RootElement.Clone();
        }
        catch (JsonException) { return null; }
    }
}
