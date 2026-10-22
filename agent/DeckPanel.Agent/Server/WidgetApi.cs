using System.Text.Json;
using DeckPanel.Core.Actions;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Models;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Monitors;
using DeckPanel.Core.Pairing;
using DeckPanel.Core.Tools;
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
        { "state", "mute_all", "mic_mute", "volume_up", "volume_down", "media_play_pause", "media_next", "media_prev",
          "monitor_blank", "monitor_release", "script_toggle" };

    public static void Map(WebApplication app)
    {
        var state = app.Services.GetRequiredService<AgentState>();
        var pairing = app.Services.GetRequiredService<PairingService>();
        var mixer = app.Services.GetRequiredService<MixerService>();
        var actions = app.Services.GetRequiredService<ActionsService>();
        var metrics = app.Services.GetRequiredService<MetricsService>();
        var monitors = app.Services.GetRequiredService<MonitorsService>();
        var tools = app.Services.GetRequiredService<ToolsService>();

        app.MapPost("/api/widget/pair", async (HttpContext ctx) =>
        {
            var body = await ReadJson(ctx);
            var pin = body?.TryGetProperty("pin", out var p) == true ? p.GetString() ?? "" : "";
            var name = body?.TryGetProperty("name", out var n) == true ? n.GetString() ?? "Виджет Android" : "Виджет Android";
            var mac = NetworkMac.Lookup(ctx.Connection.RemoteIpAddress);
            // Без PIN подключается только устройство, которое уже подключалось: его узнают по MAC-адресу в этой же сети
            var result = string.IsNullOrEmpty(pin) && state.Config.Security.TrustKnownMac
                ? pairing.RecognizeByMac(state.Config, mac) ?? PairResult.Fail("pin_required", "Введите PIN: это устройство ещё не подключалось.")
                : pairing.TryPair(state.Config, pin, name, mac);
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
            var arg = body?.TryGetProperty("arg", out var ar) == true ? ar.ToString() : null;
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
                case "monitor_blank":
                {
                    // arg: номер монитора с нуля; повторная команда возвращает экран
                    var list = monitors.GetState().Monitors.Where(m => m.Width > 0).ToList();
                    if (int.TryParse(arg, out var index) && index >= 0 && index < list.Count)
                        monitors.SetDim(list[index].Id, list[index].Dim >= 100 ? 0 : 100);
                    break;
                }
                case "monitor_release": monitors.ReleaseScreenTools(); break;
                case "script_toggle":
                    if (arg is not null) tools.ToggleScript(arg);
                    break;
                case "media_play_pause": await actions.ExecuteActionAsync("media.play_pause", new Dictionary<string, string>()); break;
                case "media_next": await actions.ExecuteActionAsync("media.next", new Dictionary<string, string>()); break;
                case "media_prev": await actions.ExecuteActionAsync("media.prev", new Dictionary<string, string>()); break;
            }
            await Task.Delay(250); // службы применяют команду в своих потоках: даём им закончить, чтобы ответ показал новое состояние
            return Results.Json(await Snapshot(mixer, actions, metrics, monitors, tools));
        });

        // Голосовой помощник (Ирина): присылает распознанную фразу, агент выполняет её и возвращает короткий ответ для озвучки.
        // Доступ по тому же токену устройства, что и у виджета: пройдите подключение по PIN один раз.
        var voice = new DeckPanel.Core.Voice.VoiceExecutor(state, mixer, actions, metrics, app.Services.GetService<DeckPanel.Core.Weather.WeatherService>(), app.Services.GetService<DeckPanel.Core.Alerts.AlertService>());
        app.MapPost("/api/voice", async (HttpContext ctx) =>
        {
            if (!Authorized(ctx, state, pairing)) return Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
            var body = await ReadJson(ctx);
            var phrase = body?.TryGetProperty("phrase", out var p) == true ? p.GetString() : null;
            if (string.IsNullOrWhiteSpace(phrase) || phrase.Length > 300)
                return Results.Json(new { error = "bad_request", message = "Нужна фраза phrase (до 300 символов)" }, statusCode: StatusCodes.Status400BadRequest);
            var result = await voice.ExecuteAsync(phrase);
            return Results.Json(new { ok = result.Success, reply = result.Reply });
        });

        app.MapGet("/api/widget/state", async (HttpContext ctx) =>
            Authorized(ctx, state, pairing)
                ? Results.Json(await Snapshot(mixer, actions, metrics, monitors, tools))
                : Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized));
    }

    private static bool Authorized(HttpContext ctx, AgentState state, PairingService pairing)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..].Trim() : null;
        return pairing.Validate(state.Config, token) is not null;
    }

    private static async Task<object> Snapshot(MixerService mixer, ActionsService actions, MetricsService metrics, MonitorsService monitors, ToolsService tools)
    {
        var s = mixer.GetState();
        var device = s.Devices?.FirstOrDefault(d => d.Flow == "render" && d.IsDefault);
        var mic = s.Channels.FirstOrDefault(x => x.Id == Channels.Microphone);

        // Показатели собираются только пока кто-то подписан: берём свежий отсчёт, при необходимости ждём его не дольше двух секунд
        MetricsSample? sample;
        metrics.Subscribe();
        try { sample = metrics.Last ?? await metrics.WaitForSampleAsync(TimeSpan.FromSeconds(2)); }
        finally { metrics.Unsubscribe(); }
        double? Metric(string key) => sample is not null && sample.Values.TryGetValue(key, out var v) ? v : null;

        return new
        {
            muteAll = s.MuteAll,
            micMuted = mic?.CreatorMuted ?? false,
            volume = (int)Math.Round((device?.Volume ?? 0) * 100),
            muted = device?.Muted ?? false,
            title = actions.Media?.Title,
            playing = actions.Media?.IsPlaying ?? false,
            cpu = Metric(MetricCatalog.CpuLoad),
            cpuTemp = Metric(MetricCatalog.CpuTemp),
            gpu = Metric(MetricCatalog.GpuLoad),
            gpuTemp = Metric(MetricCatalog.GpuTemp),
            ram = Metric(MetricCatalog.RamLoad),
            monitors = monitors.GetState().Monitors.Where(m => m.Width > 0).Select(m => new { name = m.Name, dim = m.Dim, primary = m.IsPrimary }).ToList(),
            scripts = tools.GetState().Scripts.Select(x => new { id = x.Id, name = x.Name, running = x.Running }).ToList(),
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
