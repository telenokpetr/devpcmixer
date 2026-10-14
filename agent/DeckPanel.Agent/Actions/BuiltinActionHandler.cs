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
                    if (!parameters.TryGetValue("keys", out var keys) || string.IsNullOrWhiteSpace(keys))
                        return Task.FromResult(new ActionResult(false, "Не указана комбинация клавиш"));

                    SimulateHotkey(keys);
                    return Task.FromResult(new ActionResult(true));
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

    public static void SimulateHotkey(string combo)
    {
        var parts = combo.Split(new[] { '+', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var vks = new List<byte>();

        foreach (var p in parts)
        {
            var vk = ParseVk(p);
            if (vk != 0) vks.Add(vk);
        }

        if (vks.Count == 0) return;

        // Нажимаем по порядку
        foreach (var vk in vks)
        {
            keybd_event(vk, 0, 0, UIntPtr.Zero);
        }

        Thread.Sleep(20);

        // Отпускаем в обратном порядке
        for (var i = vks.Count - 1; i >= 0; i--)
        {
            keybd_event(vks[i], 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
    }

    private static byte ParseVk(string key)
    {
        var lower = key.ToLowerInvariant();
        return lower switch
        {
            "ctrl" or "control" => 0x11,
            "shift" => 0x10,
            "alt" => 0x12,
            "win" or "windows" or "super" => 0x5B,
            "enter" or "return" => 0x0D,
            "esc" or "escape" => 0x1B,
            "space" => 0x20,
            "tab" => 0x09,
            "backspace" => 0x08,
            "delete" or "del" => 0x2E,
            "insert" => 0x2D,
            "home" => 0x24,
            "end" => 0x23,
            "pageup" or "pgup" => 0x21,
            "pagedown" or "pgdn" => 0x22,
            "up" => 0x26,
            "down" => 0x28,
            "left" => 0x25,
            "right" => 0x27,
            "media_play_pause" or "play" or "pause" => 0xB3,
            "media_next" or "next" => 0xB0,
            "media_prev" or "prev" => 0xB1,
            "media_stop" or "stop" => 0xB2,
            "volume_mute" or "volmute" => 0xAD,
            "volume_down" or "voldown" => 0xAE,
            "volume_up" or "volup" => 0xAF,
            "printscreen" or "prtscn" => 0x2C,

            // F1 - F24
            "f1" => 0x70, "f2" => 0x71, "f3" => 0x72, "f4" => 0x73,
            "f5" => 0x74, "f6" => 0x75, "f7" => 0x76, "f8" => 0x77,
            "f9" => 0x78, "f10" => 0x79, "f11" => 0x7A, "f12" => 0x7B,
            "f13" => 0x7C, "f14" => 0x7D, "f15" => 0x7E, "f16" => 0x7F,
            "f17" => 0x80, "f18" => 0x81, "f19" => 0x82, "f20" => 0x83,
            "f21" => 0x84, "f22" => 0x85, "f23" => 0x86, "f24" => 0x87,

            _ when lower.Length == 1 && lower[0] >= 'a' && lower[0] <= 'z' => (byte)(lower[0] - 'a' + 0x41),
            _ when lower.Length == 1 && lower[0] >= '0' && lower[0] <= '9' => (byte)(lower[0] - '0' + 0x30),
            _ => 0
        };
    }

    public void Dispose() { }
}
