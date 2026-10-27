using DeckPanel.Core.Monitors;

namespace DeckPanel.Core.Actions;

/// <summary>
/// Действия для кнопок пульта: курсор на следующий монитор, замок мыши, чёрный экран и снятие всего этого.
/// Мониторы нумеруются в порядке списка панели, начиная с 1.
/// </summary>
public sealed class ScreenActionHandler : IActionHandler
{
    private static readonly string[] Topologies = { "internal", "clone", "extend", "external" };
    private static readonly string[] TopologyCycle = { "extend", "internal", "external", "clone" };
    private static readonly string[] MonitorNumbers = { "1", "2", "3", "4" };
    private readonly MonitorsService _monitors;
    private int _cursorIndex = -1;

    public ScreenActionHandler(MonitorsService monitors) => _monitors = monitors;

    public IReadOnlyList<ActionDescriptor> Descriptors { get; } = new[]
    {
        new ActionDescriptor("monitor.cursor_next", "Курсор на следующий монитор", ActionCategories.System, "🖱️", Array.Empty<ActionParamDef>()),
        new ActionDescriptor("monitor.lock_toggle", "Запереть мышь в мониторе (вкл/выкл)", ActionCategories.System, "🔒",
            new[] { new ActionParamDef("monitor", "Номер монитора", "select", MonitorNumbers, "1") }),
        new ActionDescriptor("monitor.lock_active", "Запереть мышь на мониторе активного окна (вкл/выкл)", ActionCategories.System, "🔒", Array.Empty<ActionParamDef>()),
        new ActionDescriptor("monitor.primary_next", "Сделать основным следующий монитор", ActionCategories.System, "⭐", Array.Empty<ActionParamDef>()),
        new ActionDescriptor("monitor.topology", "Режим экранов", ActionCategories.System, "🖥️",
            new[] { new ActionParamDef("mode", "Режим: internal (только основной), clone (дублирование), extend (расширение), external (только второй)", "select", Topologies, "extend") }),
        new ActionDescriptor("monitor.topology_next", "Следующий режим экранов (расширение, только основной, только второй, дублирование)", ActionCategories.System, "🖥️", Array.Empty<ActionParamDef>()),
        new ActionDescriptor("monitor.blank_toggle", "Чёрный экран монитора (вкл/выкл)", ActionCategories.System, "⬛",
            new[] { new ActionParamDef("monitor", "Номер монитора", "select", MonitorNumbers, "1") }),
        new ActionDescriptor("monitor.brightness_step", "Яркость мониторов: ярче или темнее на шаг", ActionCategories.System, "🔆",
            new[] { new ActionParamDef("step", "Шаг, % (минус делает темнее)", "select", new[] { "-20", "-10", "-5", "5", "10", "20" }, "10"),
                    new ActionParamDef("target", "Какие мониторы", "select", new[] { "all", "primary", "secondary" }, "all") }),
        new ActionDescriptor("monitor.image_preset", "Применить пресет изображения (яркость, контраст, вход)", ActionCategories.System, "🎚️",
            new[] { new ActionParamDef("preset", "Название пресета", "text", Array.Empty<string>(), "") }),
        new ActionDescriptor("monitor.release", "Снять затемнение и замок мыши", ActionCategories.System, "🔓", Array.Empty<ActionParamDef>()),
    };

    public Task<ActionResult> ExecuteAsync(string actionType, IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default)
    {
        var monitors = _monitors.GetState().Monitors.Where(m => m.Width > 0).ToList();
        if (monitors.Count == 0 && actionType != "monitor.release") return Done(false, "Мониторы не найдены");

        switch (actionType)
        {
            case "monitor.cursor_next":
                _cursorIndex = (_cursorIndex + 1) % monitors.Count;
                return Done(_monitors.MoveCursorTo(monitors[_cursorIndex].Id), "Не удалось перенести курсор");

            case "monitor.lock_toggle":
            {
                if (monitors.Any(m => m.CursorLocked)) return Done(_monitors.LockCursor(null), null);
                return Pick(monitors, parameters) is { } m ? Done(_monitors.LockCursor(m.Id), "Не удалось запереть мышь") : Done(false, "Нет монитора с таким номером");
            }

            case "monitor.lock_active":
                _monitors.ToggleLockActiveMonitor();
                return Done(true, null);

            case "monitor.primary_next":
            {
                var current = monitors.FindIndex(m => m.IsPrimary);
                var next = monitors[(current + 1) % monitors.Count];
                return Done(_monitors.SetPrimary(next.Id), "Не удалось сменить основной монитор");
            }

            case "monitor.topology":
                return Done(parameters.TryGetValue("mode", out var mode) && _monitors.SetTopology(mode), "Неизвестный режим экранов");

            case "monitor.topology_next":
            {
                var now = _monitors.GetState().CurrentTopology;
                var at = Array.IndexOf(TopologyCycle, now);
                return Done(_monitors.SetTopology(TopologyCycle[(at + 1) % TopologyCycle.Length]), "Не удалось сменить режим экранов");
            }

            case "monitor.blank_toggle":
            {
                if (Pick(monitors, parameters) is not { } m) return Done(false, "Нет монитора с таким номером");
                return Done(_monitors.SetDim(m.Id, m.Dim >= 100 ? 0 : 100), "Не удалось затемнить монитор");
            }

            case "monitor.brightness_step":
            {
                var step = parameters.TryGetValue("step", out var raw) && int.TryParse(raw, out var n) ? n : 10;
                var target = parameters.TryGetValue("target", out var t) ? t : "all";
                return Done(_monitors.AdjustBrightness(step, target) is not null, "Монитор не поддерживает регулировку яркости");
            }

            case "monitor.image_preset":
                return Done(parameters.TryGetValue("preset", out var presetName) && _monitors.ApplyImagePreset(presetName) is not null, "Нет такого пресета изображения");

            case "monitor.release":
                _monitors.ReleaseScreenTools();
                return Done(true, null);

            default:
                return Done(false, $"Неизвестное действие {actionType}");
        }
    }

    private static DisplayMonitor? Pick(List<DisplayMonitor> monitors, IReadOnlyDictionary<string, string> parameters)
    {
        var number = parameters.TryGetValue("monitor", out var raw) && int.TryParse(raw, out var n) ? n : 1;
        return number >= 1 && number <= monitors.Count ? monitors[number - 1] : null;
    }

    private static Task<ActionResult> Done(bool ok, string? error) => Task.FromResult(new ActionResult(ok, ok ? null : error));

    public void Dispose() { }
}
