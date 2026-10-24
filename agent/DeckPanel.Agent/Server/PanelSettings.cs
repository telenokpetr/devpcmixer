using System.Diagnostics;
using System.Text.Json;
using DeckPanel.Agent.WinSystem;
using DeckPanel.Core.Models;
using DeckPanel.Core.Protocol;

namespace DeckPanel.Agent.Server;

public sealed partial class WsHub
{
    private object SettingsSnapshot()
    {
        lock (_state.SyncRoot) return new
        {
            type = "settings", agentName = _state.Config.AgentName, autoStart = AutoStartManager.IsEnabled(),
            weather = _state.Config.Weather, screensaver = _state.Config.Screensaver,
            internet = _state.Config.Internet, appearance = _state.Config.Appearance, alerts = _state.Config.Alerts,
            windowsSaverAvailable = File.Exists(Path.Combine(AppContext.BaseDirectory, "screensaver", "DeckPanel.Screensaver.exe")),
        };
    }
    private async Task ChangeSettingsAsync(WsSession session, JsonElement root, string? id, CancellationToken ct)
    {
        try
        {
            var section = root.GetProperty("section").GetString();
            var value = root.GetProperty("value");
            lock (_state.SyncRoot)
            {
                if (section == "weather") _state.Config.Weather = PanelSettingsValidation.ReadWeather(value);
                else if (section == "screensaver") _state.Config.Screensaver = PanelSettingsValidation.ReadScreensaver(value);
                else if (section == "alerts") _state.Config.Alerts = PanelSettingsValidation.ReadAlerts(value);
                else if (section == "appearance") _state.Config.Appearance = PanelSettingsValidation.ReadAppearance(value);
                else if (section == "internet") _state.Config.Internet = PanelSettingsValidation.ReadInternet(value);
                else if (section == "general")
                {
                    var name = value.GetProperty("agentName").GetString()?.Trim();
                    var autoStart = value.GetProperty("autoStart").GetBoolean();
                    if (name is null || name.Length is < 1 or > 80) throw new ArgumentException("Название ПК: от 1 до 80 символов");
                    if (autoStart != AutoStartManager.IsEnabled() && !AutoStartManager.SetEnabled(autoStart)) throw new ArgumentException("Windows не сохранила автозапуск");
                    _state.Config.AgentName = name;
                }
                else throw new ArgumentException("Неизвестный раздел настроек");
                _state.Persist();
            }
            await BroadcastAsync(SettingsSnapshot());
            if (section == "weather") _ = _weather.RefreshAsync();
            if (section == "internet") _internet.ConfigChanged();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        { await session.SendAsync(new ErrorMessage("bad_settings", e is ArgumentException ? e.Message : "Проверьте формат настроек", id), ct); }
    }
    private async Task ScreensaverActionAsync(WsSession session, JsonElement root, string? id, CancellationToken ct)
    {
        // Only an explicit local UI click can launch desktop windows; a paired tablet cannot do this.
        if (!System.Net.IPAddress.IsLoopback(session.Remote))
        { await session.SendAsync(new ErrorMessage("local_only", "Откройте настройки на самом ПК", id), ct); return; }
        var op = root.TryGetProperty("op", out var field) ? field.GetString() : null;
        var path = Path.Combine(AppContext.BaseDirectory, "screensaver", "DeckPanel.Screensaver.exe");
        try
        {
            if (!File.Exists(path)) throw new IOException("Установите новую версию DeckPanel с заставкой Windows");
            if (op == "preview") Process.Start(new ProcessStartInfo(path, "/s") { UseShellExecute = false });
            else if (op == "windows_settings")
            {
                var registered = Path.Combine(Environment.SystemDirectory, "DeckPanel.scr");
                var process = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "rundll32.exe")) { UseShellExecute = false };
                process.ArgumentList.Add("desk.cpl,InstallScreenSaver"); process.ArgumentList.Add(File.Exists(registered) ? registered : Path.ChangeExtension(path,"scr")); Process.Start(process);
            }
            else throw new IOException("Неизвестное действие заставки");
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
        { await session.SendAsync(new ErrorMessage("screensaver", e.Message, id), ct); }
    }
}
