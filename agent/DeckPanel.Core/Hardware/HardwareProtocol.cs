using System.Globalization;
using System.Text.Json;
using DeckPanel.Core.Actions;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Models;
using DeckPanel.Core.Protocol;
using DeckPanel.Core.State;

namespace DeckPanel.Core.Hardware;

public enum HardwareCommandType
{
    Unknown,
    EncoderDelta,
    EncoderButton,
    ActionButton,
    PageNext,
    PagePrev,
    PageSet,
    ProfileNext,
    ProfilePrev,
    Ping,
    Hello,
    Json,
    MicFrame,
}

public sealed record HardwareCommand(
    HardwareCommandType Type,
    int Index = -1,
    int Delta = 0,
    string? StringParam = null,
    JsonDocument? JsonDoc = null,
    short[]? Samples = null);

/// <summary>
/// Разборщик и генератор команд компактного аппаратного протокола DeckPanel (Serial / UART / Bluetooth / Wi-Fi).
/// Поддерживает как компактные текстовые команды (ENC, BTN, VU), так и произвольные JSON-сообщения.
/// </summary>
public static class HardwareProtocol
{
    public static HardwareCommand ParseLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return new HardwareCommand(HardwareCommandType.Unknown);

        line = line.Trim();

        // Если это JSON пакет
        if (line.StartsWith('{') && line.EndsWith('}'))
        {
            try
            {
                var doc = JsonDocument.Parse(line);
                return new HardwareCommand(HardwareCommandType.Json, JsonDoc: doc);
            }
            catch
            {
                return new HardwareCommand(HardwareCommandType.Unknown);
            }
        }

        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
            return new HardwareCommand(HardwareCommandType.Unknown);

        var cmd = parts[0].ToUpperInvariant();
        switch (cmd)
        {
            case "PING":
                return new HardwareCommand(HardwareCommandType.Ping);

            case "HELLO":
                return new HardwareCommand(HardwareCommandType.Hello);

            case "PAGE_NEXT":
            case "NEXT_PAGE":
                return new HardwareCommand(HardwareCommandType.PageNext);

            case "PAGE_PREV":
            case "PREV_PAGE":
                return new HardwareCommand(HardwareCommandType.PagePrev);

            case "PROFILE_NEXT" or "NEXT_PROFILE":
                return new HardwareCommand(HardwareCommandType.ProfileNext);

            case "PROFILE_PREV" or "PREV_PROFILE":
                return new HardwareCommand(HardwareCommandType.ProfilePrev);

            case "MIC" when parts.Length == 2:
            {
                var samples = HardwareMic.DecodeFrame(parts[1]);
                return samples is null
                    ? new HardwareCommand(HardwareCommandType.Unknown)
                    : new HardwareCommand(HardwareCommandType.MicFrame, Samples: samples);
            }

            case "PAGE" when parts.Length > 1:
                return new HardwareCommand(HardwareCommandType.PageSet, StringParam: parts[1]);

            case "ENC" when parts.Length >= 3:
            {
                if (int.TryParse(parts[1], out var idx) && int.TryParse(parts[2], NumberStyles.Integer | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var delta))
                    return new HardwareCommand(HardwareCommandType.EncoderDelta, idx, delta);
                return new HardwareCommand(HardwareCommandType.Unknown);
            }

            case "ENC_BTN" or "ENC_CLICK" or "ENC_MUTE" when parts.Length >= 2:
            {
                if (int.TryParse(parts[1], out var idx))
                    return new HardwareCommand(HardwareCommandType.EncoderButton, idx);
                return new HardwareCommand(HardwareCommandType.Unknown);
            }

            case "BTN" or "BUTTON" or "ACT" when parts.Length >= 2:
            {
                if (int.TryParse(parts[1], out var idx))
                    return new HardwareCommand(HardwareCommandType.ActionButton, idx);
                return new HardwareCommand(HardwareCommandType.Unknown);
            }

            default:
                return new HardwareCommand(HardwareCommandType.Unknown);
        }
    }

    /// <summary>
    /// Выполняет распарсенную аппаратную команду над текущим состоянием микшера, страниц и действий агента.
    /// Возвращает текстовый ответ для контроллера (если нужен) или null.
    /// </summary>
    public static async Task<string?> ExecuteCommandAsync(
        HardwareCommand cmd,
        AgentState state,
        MixerService mixer,
        ActionsService actions,
        double volumeStep = 2.0,
        CancellationToken ct = default)
    {
        switch (cmd.Type)
        {
            case HardwareCommandType.MicFrame:
                return null; // звук обрабатывает мост, до микшера он не доходит

            case HardwareCommandType.Ping:
                return "PONG";

            case HardwareCommandType.Hello:
                return $"WELCOME DeckPanel {state.Version}";

            case HardwareCommandType.PageNext:
            case HardwareCommandType.PagePrev:
            {
                var prof = state.ActiveProfile;
                if (prof.Pages.Count <= 1) return null;
                var curIdx = prof.Pages.FindIndex(p => p.Id == prof.ActivePageId);
                if (curIdx < 0) curIdx = 0;
                var delta = cmd.Type == HardwareCommandType.PageNext ? 1 : -1;
                var nextIdx = (curIdx + delta + prof.Pages.Count) % prof.Pages.Count;
                state.SetPage(prof.Pages[nextIdx].Id);
                return $"PAGE {nextIdx} {prof.Pages[nextIdx].Name}";
            }

            case HardwareCommandType.ProfileNext:
            case HardwareCommandType.ProfilePrev:
            {
                var profiles = state.Snapshot().Profiles;
                if (profiles.Count <= 1) return null;
                var activeId = state.ActiveProfile.Id;
                var cur = profiles.ToList().FindIndex(p => p.Id == activeId);
                if (cur < 0) cur = 0;
                var step = cmd.Type == HardwareCommandType.ProfileNext ? 1 : -1;
                var next = (cur + step + profiles.Count) % profiles.Count;
                state.SetProfile(profiles[next].Id);
                return $"PROFILE {next} {profiles[next].Name}";
            }

            case HardwareCommandType.PageSet:
            {
                if (!string.IsNullOrEmpty(cmd.StringParam))
                {
                    var prof = state.ActiveProfile;
                    // Если передан номер страницы (0..N) или ID
                    if (int.TryParse(cmd.StringParam, out var pageNum) && pageNum >= 0 && pageNum < prof.Pages.Count)
                    {
                        state.SetPage(prof.Pages[pageNum].Id);
                        return $"PAGE {pageNum} {prof.Pages[pageNum].Name}";
                    }
                    if (state.SetPage(cmd.StringParam))
                        return $"PAGE {state.ActivePage.Name}";
                }
                return null;
            }

            case HardwareCommandType.EncoderDelta:
            {
                var page = state.ActivePage;
                var track = page.Tracks.FirstOrDefault(t => t.Index == cmd.Index);
                if (track is null || string.IsNullOrEmpty(track.Channel))
                    return null;

                if (track.Channel.StartsWith(MixerService.AppTrackPrefix))
                {
                    var app = FindApp(mixer.GetState(), track.Channel);
                    if (app is null) return null;
                    var newVol = Math.Clamp(app.Volume + (cmd.Delta * volumeStep), 0.0, 100.0);
                    mixer.SetApp(app.Process, newVol, null);
                    return $"TRACK {cmd.Index} {track.Channel} {(int)newVol} {(app.Muted ? 1 : 0)} {track.Name} {track.Color}";
                }

                // Если это аудиоканал
                if (!track.Channel.StartsWith("metric:"))
                {
                    var mState = mixer.GetState();
                    var chan = mState.Channels.FirstOrDefault(c => c.Id == track.Channel);
                    if (chan is not null)
                    {
                        var curVol = mState.ActiveMix == "creator" ? chan.Creator : chan.Audience;
                        var newVol = Math.Clamp(curVol + (cmd.Delta * volumeStep), 0.0, 100.0);
                        mixer.SetVolume(track.Channel, mState.ActiveMix, newVol);
                        return $"TRACK {cmd.Index} {track.Channel} {(int)newVol} {(chan.CreatorMuted ? 1 : 0)} {track.Name} {track.Color}";
                    }
                }
                return null;
            }

            case HardwareCommandType.EncoderButton:
            {
                var page = state.ActivePage;
                var track = page.Tracks.FirstOrDefault(t => t.Index == cmd.Index);
                if (track is null || string.IsNullOrEmpty(track.Channel))
                    return null;

                if (track.Channel.StartsWith(MixerService.AppTrackPrefix))
                {
                    var app = FindApp(mixer.GetState(), track.Channel);
                    if (app is null) return null;
                    mixer.SetApp(app.Process, null, !app.Muted);
                    return $"TRACK {cmd.Index} {track.Channel} {(int)app.Volume} {(!app.Muted ? 1 : 0)} {track.Name} {track.Color}";
                }

                if (!track.Channel.StartsWith("metric:"))
                {
                    var mState = mixer.GetState();
                    var chan = mState.Channels.FirstOrDefault(c => c.Id == track.Channel);
                    if (chan is not null)
                    {
                        var isMuted = mState.ActiveMix == "creator" ? chan.CreatorMuted : chan.AudienceMuted;
                        mixer.SetMute(track.Channel, mState.ActiveMix, !isMuted);
                        var curVol = mState.ActiveMix == "creator" ? chan.Creator : chan.Audience;
                        return $"TRACK {cmd.Index} {track.Channel} {(int)curVol} {(!isMuted ? 1 : 0)} {track.Name} {track.Color}";
                    }
                }
                return null;
            }

            case HardwareCommandType.ActionButton:
            {
                var res = await actions.ExecuteSlotAsync(cmd.Index, ct);
                return res.Success ? $"ACT_OK {cmd.Index}" : $"ACT_ERR {cmd.Index} {res.Error}";
            }

            case HardwareCommandType.Json when cmd.JsonDoc is not null:
            {
                // Поддержка JSON-сообщений через Serial
                var root = cmd.JsonDoc.RootElement;
                if (root.TryGetProperty("type", out var typeProp) && typeProp.ValueKind == JsonValueKind.String)
                {
                    var type = typeProp.GetString();
                    if (type == "set_volume")
                    {
                        var ch = root.GetProperty("channel").GetString();
                        var mix = root.GetProperty("mix").GetString();
                        var val = root.GetProperty("value").GetDouble();
                        if (ch is not null && mix is not null)
                            mixer.SetVolume(ch, mix, val);
                        return "{\"status\":\"ok\"}";
                    }
                    if (type == "set_mute")
                    {
                        var ch = root.GetProperty("channel").GetString();
                        var mix = root.GetProperty("mix").GetString();
                        var muted = root.GetProperty("muted").GetBoolean();
                        if (ch is not null && mix is not null)
                            mixer.SetMute(ch, mix, muted);
                        return "{\"status\":\"ok\"}";
                    }
                    if (type == "run_action")
                    {
                        if (root.TryGetProperty("slotIndex", out var si))
                        {
                            var res = await actions.ExecuteSlotAsync(si.GetInt32(), ct);
                            return res.Success ? "{\"status\":\"ok\"}" : $"{{\"status\":\"error\",\"error\":\"{res.Error}\"}}";
                        }
                    }
                }
                return null;
            }

            default:
                return null;
        }
    }

    /// <summary>Приложение, к которому привязан трек app:&lt;процесс&gt;, или null, если оно сейчас не играет.</summary>
    private static AppState? FindApp(MixerState state, string trackChannel)
    {
        var key = trackChannel[MixerService.AppTrackPrefix.Length..];
        return state.Apps.FirstOrDefault(a => string.Equals(MixerService.NormalizeProcess(a.Process), key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Генерирует строку состояния треков активной страницы для экрана консоли (ESP32/CrowPanel).
    /// </summary>
    public static string FormatTrackState(int index, TrackSlot track, MixerState mixerState)
    {
        if (string.IsNullOrEmpty(track.Channel) || track.Channel.StartsWith("metric:"))
        {
            var cleanName = string.IsNullOrEmpty(track.Name) ? "None" : track.Name.Replace(' ', '_');
            var cleanColor = string.IsNullOrEmpty(track.Color) ? "#888888" : track.Color;
            return $"TRACK {index} {track.Channel ?? "none"} 0 0 {cleanName} {cleanColor}";
        }

        if (track.Channel.StartsWith(MixerService.AppTrackPrefix))
        {
            var app = FindApp(mixerState, track.Channel);
            var appName = (string.IsNullOrEmpty(track.Name) ? app?.Name ?? track.Channel[MixerService.AppTrackPrefix.Length..] : track.Name).Replace(' ', '_');
            return $"TRACK {index} {track.Channel} {(int)(app?.Volume ?? 0)} {(app?.Muted == true ? 1 : 0)} {appName} {(string.IsNullOrEmpty(track.Color) ? "#06b6d4" : track.Color)}";
        }

        var chan = mixerState.Channels.FirstOrDefault(c => c.Id == track.Channel);
        var vol = chan is not null ? (int)(mixerState.ActiveMix == "creator" ? chan.Creator : chan.Audience) : 0;
        var muted = (chan is not null && (mixerState.ActiveMix == "creator" ? chan.CreatorMuted : chan.AudienceMuted)) ? 1 : 0;
        var name = string.IsNullOrEmpty(track.Name) ? (Channels.All.FirstOrDefault(c => c.Id == track.Channel)?.Name ?? track.Channel) : track.Name;
        name = name.Replace(' ', '_');
        var color = string.IsNullOrEmpty(track.Color) ? "#ffc83d" : track.Color;

        return $"TRACK {index} {track.Channel} {vol} {muted} {name} {color}";
    }

    /// <summary>
    /// Генерирует строку VU-уровней для треков страницы: VU 45,62,0,12
    /// </summary>
    public static string FormatVuLevels(Page activePage, IReadOnlyDictionary<string, int> vuLevels)
    {
        var vals = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            var track = activePage.Tracks.FirstOrDefault(t => t.Index == i);
            if (track is not null && !string.IsNullOrEmpty(track.Channel) && !track.Channel.StartsWith("metric:"))
            {
                vuLevels.TryGetValue(track.Channel, out var lvl);
                vals.Add(lvl);
            }
            else
            {
                vals.Add(0);
            }
        }
        return $"VU {string.Join(",", vals)}";
    }

    /// <summary>
    /// Генерирует строку базовых метрик: METRICS 24 62 48 (CPU, GPU temp, RAM)
    /// </summary>
    public static string FormatMetrics(MetricsSample? sample)
    {
        if (sample is null) return "METRICS 0 0 0";

        var cpu = sample.Values.TryGetValue(MetricCatalog.CpuLoad, out var cVal) && cVal is not null ? (int)cVal.Value : 0;
        var gpuTemp = sample.Values.TryGetValue(MetricCatalog.GpuTemp, out var gVal) && gVal is not null ? (int)gVal.Value : 0;
        var ram = sample.Values.TryGetValue(MetricCatalog.RamLoad, out var rVal) && rVal is not null ? (int)rVal.Value : 0;

        return $"METRICS {cpu} {gpuTemp} {ram}";
    }
}
