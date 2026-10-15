using DeckPanel.Core.Actions;

namespace DeckPanel.Agent.Widget;

/// <summary>Действия мини-микшера на рабочем столе ПК: для кнопок пульта, горячих клавиш и панели.</summary>
internal sealed class WidgetActionHandler : IActionHandler
{
    private readonly MiniMixerHost _widget;

    public WidgetActionHandler(MiniMixerHost widget) => _widget = widget;

    public IReadOnlyList<ActionDescriptor> Descriptors { get; } = new[]
    {
        new ActionDescriptor("widget.toggle", "Мини-микшер на ПК: показать или скрыть", ActionCategories.Audio, "🎚️", Array.Empty<ActionParamDef>()),
        new ActionDescriptor("widget.show", "Мини-микшер на ПК: показать", ActionCategories.Audio, "🎚️", Array.Empty<ActionParamDef>()),
        new ActionDescriptor("widget.hide", "Мини-микшер на ПК: скрыть", ActionCategories.Audio, "🎚️", Array.Empty<ActionParamDef>()),
    };

    public Task<ActionResult> ExecuteAsync(string actionType, IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default)
    {
        switch (actionType)
        {
            case "widget.toggle": _widget.Toggle(); break;
            case "widget.show": _widget.Show(); break;
            case "widget.hide": _widget.Hide(); break;
            default: return Task.FromResult(new ActionResult(false, $"Неизвестное действие {actionType}"));
        }
        return Task.FromResult(new ActionResult(true));
    }

    public void Dispose() { }
}
