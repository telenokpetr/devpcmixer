using System.Diagnostics;
using System.Runtime.InteropServices;
using DeckPanel.Core.Actions;

namespace DeckPanel.Agent.Actions;

/// <summary>
/// Обработчик базовых действий: эмуляция нажатия горячих клавиш (SendInput / keybd_event),
/// запуск приложений и ссылок, системные команды (блокировка, сон).
/// </summary>
public sealed class BuiltinActionHandler : IActionHandler
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern bool LockWorkStation();

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

    public IReadOnlyList<ActionDescriptor> Descriptors { get; } = new[]
    {
        new ActionDescriptor(
            "hotkey",
            "Горячая клавиша",
            ActionCategories.System,
            "⌨️",
            new[] { new ActionParamDef("keys", "Комбинация клавиш", "text", null, "Ctrl+C") }),

        new ActionDescriptor(
            "launch",
            "Запуск файла или URL",
            ActionCategories.System,
            "🚀",
            new[] { new ActionParamDef("target", "Путь к файлу или URL", "text", null, "https://") }),

        new ActionDescriptor(
            "system.lock",
            "Заблокировать ПК",
            ActionCategories.System,
            "🔒",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "system.sleep",
            "Спящий режим",
            ActionCategories.System,
            "💤",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "audio.mute_all",
            "Заглушить всё (Mute All)",
            ActionCategories.Audio,
            "🔇",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "audio.mute_channel",
            "Mute канала",
            ActionCategories.Audio,
            "🔈",
            new[] { new ActionParamDef("channel", "Канал", "select", new[] { "game", "chat", "music", "system", "aux", "mic" }, "chat") }),

        new ActionDescriptor(
            "audio.link_toggle",
            "Связать миксы (Link)",
            ActionCategories.Audio,
            "🔗",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "audio.switch_device",
            "Выбрать устройство вывода (Windows)",
            ActionCategories.Audio,
            "🎧",
            new[] { new ActionParamDef("deviceId", "ID устройства", "text", null, "") }),

        new ActionDescriptor(
            "audio.toggle_device",
            "Переключить вывод (Наушники/Колонки)",
            ActionCategories.Audio,
            "🔄",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "audio.set_audience_device",
            "Выбрать выход Audience (OBS)",
            ActionCategories.Audio,
            "👥",
            new[] { new ActionParamDef("deviceId", "ID устройства вывода", "text", null, "") }),

        new ActionDescriptor(
            "navigation.page",
            "Перейти на страницу",
            ActionCategories.Navigation,
            "📄",
            new[] { new ActionParamDef("pageId", "ID страницы", "text", null, "") }),

        new ActionDescriptor(
            "navigation.profile",
            "Перейти в профиль",
            ActionCategories.Navigation,
            "📁",
            new[] { new ActionParamDef("profileId", "ID профиля", "text", null, "") }),
    };

    public Task<ActionResult> ExecuteAsync(string actionType, IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default)
    {
        try
        {
            switch (actionType)
            {
                case "hotkey":
                {
                    parameters.TryGetValue("keys", out var keys);
                    var error = TrySimulateHotkey(keys);
                    return Task.FromResult(error is null ? new ActionResult(true) : new ActionResult(false, error));
                }

                case "launch":
                {
                    if (!parameters.TryGetValue("target", out var target) || string.IsNullOrWhiteSpace(target))
                        return Task.FromResult(new ActionResult(false, "Не указан путь или ссылка"));

                    Process.Start(new ProcessStartInfo
                    {
                        FileName = target,
                        UseShellExecute = true,
                    });
                    return Task.FromResult(new ActionResult(true));
                }

                case "system.lock":
                {
                    LockWorkStation();
                    return Task.FromResult(new ActionResult(true));
                }

                case "system.sleep":
                {
                    SetSuspendState(false, true, false);
                    return Task.FromResult(new ActionResult(true));
                }

                default:
                    return Task.FromResult(new ActionResult(false, $"Неизвестное действие: {actionType}"));
            }
        }
        catch (Exception ex)
        {
            return Task.FromResult(new ActionResult(false, ex.Message));
        }
    }

    /// <summary>Нажимает сочетание. Недействительное сочетание не нажимается вовсе, а не частично. Ошибки игнорируются.</summary>
    public static void SimulateHotkey(string combo) => TrySimulateHotkey(combo);

    /// <summary>Нажимает сочетание и возвращает текст ошибки, если оно недействительно. null означает успех.</summary>
    public static string? TrySimulateHotkey(string? combo)
    {
        var parsed = HotkeyParser.Parse(combo);
        if (!parsed.Success) return parsed.Error;

        var keys = parsed.Keys;

        // Нажимаем по порядку
        foreach (var vk in keys)
            keybd_event(vk, 0, KeyFlags(vk, up: false), UIntPtr.Zero);

        Thread.Sleep(20);

        // Отпускаем в обратном порядке
        for (var i = keys.Count - 1; i >= 0; i--)
            keybd_event(keys[i], 0, KeyFlags(keys[i], up: true), UIntPtr.Zero);

        return null;
    }

    private static uint KeyFlags(byte vk, bool up) =>
        (HotkeyParser.IsExtended(vk) ? KEYEVENTF_EXTENDEDKEY : 0u) | (up ? KEYEVENTF_KEYUP : 0u);

    public void Dispose() { }
}
