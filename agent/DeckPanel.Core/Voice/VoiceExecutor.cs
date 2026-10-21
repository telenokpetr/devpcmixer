using DeckPanel.Core.Actions;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Models;
using DeckPanel.Core.State;

namespace DeckPanel.Core.Voice;

public sealed record VoiceResult(bool Success, string Reply);

/// <summary>Выполняет голосовые команды над микшером, страницами и действиями. Ответ короткий, чтобы помощник мог его произнести.</summary>
public sealed class VoiceExecutor
{
    private readonly AgentState _state;
    private readonly MixerService _mixer;
    private readonly ActionsService _actions;

    public VoiceExecutor(AgentState state, MixerService mixer, ActionsService actions)
    {
        _state = state;
        _mixer = mixer;
        _actions = actions;
    }

    public async Task<VoiceResult> ExecuteAsync(string? phrase, CancellationToken ct = default)
    {
        var intent = VoiceCommands.Parse(phrase);
        switch (intent.Kind)
        {
            case VoiceIntentKind.None:
                return new VoiceResult(false, "Не поняла команду");

            case VoiceIntentKind.SetVolume:
                return SetVolume(intent.Channel, intent.Value);

            case VoiceIntentKind.Louder or VoiceIntentKind.Quieter:
            {
                var delta = intent.Kind == VoiceIntentKind.Louder ? intent.Value : -intent.Value;
                var current = CurrentVolume(intent.Channel);
                if (current is null) return new VoiceResult(false, "Не нашла этот канал");
                return SetVolume(intent.Channel, (int)Math.Clamp(current.Value + delta, 0, 100));
            }

            case VoiceIntentKind.Mute or VoiceIntentKind.Unmute:
            {
                var muted = intent.Kind == VoiceIntentKind.Mute;
                if (intent.Channel is null)
                {
                    var device = _mixer.GetState().Devices?.FirstOrDefault(d => d.Flow == "render" && d.IsDefault);
                    if (device is null) return new VoiceResult(false, "Не нашла основное устройство вывода");
                    _mixer.SetDeviceVolume(device.Id, null, muted);
                    return new VoiceResult(true, muted ? "Звук выключен" : "Звук включён");
                }
                if (!ChannelExists(intent.Channel)) return new VoiceResult(false, "Не нашла этот канал");
                _mixer.SetMute(intent.Channel, ActiveMix(), muted);
                return new VoiceResult(true, $"{(muted ? "Выключила" : "Включила")} звук {VoiceCommands.ChannelTitle(intent.Channel)}");
            }

            case VoiceIntentKind.MuteAll or VoiceIntentKind.UnmuteAll:
            {
                var mute = intent.Kind == VoiceIntentKind.MuteAll;
                _mixer.SetMuteAll(mute);
                return new VoiceResult(true, mute ? "Весь звук выключен" : "Весь звук включён");
            }

            case VoiceIntentKind.Mix:
                _mixer.SetMix(intent.Text!);
                return new VoiceResult(true, intent.Text == "audience" ? "Микс зрителей" : "Ваш микс");

            case VoiceIntentKind.Page:
                return SwitchPage(intent.Value);

            case VoiceIntentKind.Profile:
                return SwitchProfile(intent.Value);

            case VoiceIntentKind.Topology:
                return await Action("monitor.topology", $"Режим экранов изменён", ct, ("mode", intent.Text!));

            case VoiceIntentKind.LockMouse:
                return await Action("monitor.lock_active", "Мышь заперта", ct);

            case VoiceIntentKind.UnlockMouse:
                return await Action("monitor.release", "Замок снят", ct);

            case VoiceIntentKind.BlackScreen:
                return await Action("monitor.blank_toggle", "Готово", ct, ("monitor", "2"));

            case VoiceIntentKind.Release:
                return await Action("monitor.release", "Экраны возвращены", ct);

            case VoiceIntentKind.NextDisplay:
                return await Action("monitor.cursor_next", "Курсор перенесён", ct);
        }
        return new VoiceResult(false, "Не поняла команду");
    }

    private VoiceResult SetVolume(string? channel, int value)
    {
        if (channel is null)
        {
            var device = _mixer.GetState().Devices?.FirstOrDefault(d => d.Flow == "render" && d.IsDefault);
            if (device is null) return new VoiceResult(false, "Не нашла основное устройство вывода");
            _mixer.SetDeviceVolume(device.Id, value / 100f, false);
            return new VoiceResult(true, $"Громкость {value} процентов");
        }
        if (!ChannelExists(channel)) return new VoiceResult(false, "Не нашла этот канал");
        _mixer.SetVolume(channel, ActiveMix(), value);
        return new VoiceResult(true, $"Громкость {VoiceCommands.ChannelTitle(channel)} {value} процентов");
    }

    private double? CurrentVolume(string? channel)
    {
        var s = _mixer.GetState();
        if (channel is null)
            return s.Devices?.FirstOrDefault(d => d.Flow == "render" && d.IsDefault) is { } d ? Math.Round(d.Volume * 100) : null;
        var ch = s.Channels.FirstOrDefault(c => c.Id == channel);
        return ch is null ? null : (ActiveMix() == MixNames.Audience ? ch.Audience : ch.Creator);
    }

    private bool ChannelExists(string channel) => _mixer.GetState().Channels.Any(c => c.Id == channel);

    private string ActiveMix() => _mixer.GetState().ActiveMix;

    private VoiceResult SwitchPage(int direction)
    {
        var profile = _state.ActiveProfile;
        if (profile.Pages.Count <= 1) return new VoiceResult(false, "Страница одна");
        var index = profile.Pages.FindIndex(p => p.Id == profile.ActivePageId);
        var next = profile.Pages[(Math.Max(index, 0) + direction + profile.Pages.Count) % profile.Pages.Count];
        _state.SetPage(next.Id);
        return new VoiceResult(true, $"Страница {next.Name}");
    }

    private VoiceResult SwitchProfile(int direction)
    {
        var profiles = _state.Snapshot().Profiles;
        if (profiles.Count <= 1) return new VoiceResult(false, "Профиль один");
        var activeId = _state.ActiveProfile.Id;
        var index = profiles.ToList().FindIndex(p => p.Id == activeId);
        var next = profiles[(Math.Max(index, 0) + direction + profiles.Count) % profiles.Count];
        _state.SetProfile(next.Id);
        return new VoiceResult(true, $"Профиль {next.Name}");
    }

    private async Task<VoiceResult> Action(string type, string reply, CancellationToken ct, params (string Key, string Value)[] parameters)
    {
        var dict = parameters.ToDictionary(p => p.Key, p => p.Value);
        var result = await _actions.ExecuteActionAsync(type, dict, ct);
        return result.Success ? new VoiceResult(true, reply) : new VoiceResult(false, result.Error ?? "Не получилось");
    }
}
