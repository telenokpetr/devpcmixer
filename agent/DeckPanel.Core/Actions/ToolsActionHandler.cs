using DeckPanel.Core.Tools;

namespace DeckPanel.Core.Actions;

/// <summary>Действия для кнопок пульта и горячих клавиш: запуск и остановка скриптов, автокликер.</summary>
public sealed class ToolsActionHandler : IActionHandler
{
    private readonly ToolsService _tools;

    public ToolsActionHandler(ToolsService tools) => _tools = tools;

    // Список скриптов собирается при каждом обращении: добавленный в панели скрипт сразу виден в редакторе кнопки
    public IReadOnlyList<ActionDescriptor> Descriptors
    {
        get
        {
            var names = _tools.ScriptNames();
            ActionParamDef[] script = { new("script", "Скрипт", "select", names.Count == 0 ? new[] { "" } : names, names.FirstOrDefault()) };
            return new[]
            {
                new ActionDescriptor("script.toggle", "Скрипт: запустить или остановить", ActionCategories.System, "📜", script),
                new ActionDescriptor("script.start", "Скрипт: запустить", ActionCategories.System, "▶️", script),
                new ActionDescriptor("script.stop", "Скрипт: остановить", ActionCategories.System, "⏹️", script),
                new ActionDescriptor("script.restart", "Скрипт: перезапустить", ActionCategories.System, "🔁", script),
                new ActionDescriptor("autoclicker.toggle", "Автокликер: включить или выключить", ActionCategories.System, "🖱️", Array.Empty<ActionParamDef>()),
                new ActionDescriptor("autoclicker.start", "Автокликер: включить", ActionCategories.System, "🖱️", Array.Empty<ActionParamDef>()),
                new ActionDescriptor("autoclicker.stop", "Автокликер: выключить", ActionCategories.System, "🛑", Array.Empty<ActionParamDef>()),
            };
        }
    }

    public Task<ActionResult> ExecuteAsync(string actionType, IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default)
    {
        if (actionType.StartsWith("autoclicker.", StringComparison.Ordinal))
        {
            switch (actionType)
            {
                case "autoclicker.toggle": return Done(_tools.ToggleClicker(), "Автокликер недоступен");
                case "autoclicker.start": return Done(_tools.StartClicker(), "Автокликер недоступен");
                case "autoclicker.stop": _tools.StopClicker(); return Done(true, null);
            }
            return Done(false, $"Неизвестное действие {actionType}");
        }

        var name = parameters.TryGetValue("script", out var s) ? s : "";
        var script = _tools.FindScript(name);
        if (script is null) return Done(false, string.IsNullOrWhiteSpace(name) ? "Не выбран скрипт" : $"Скрипт «{name}» не найден в списке");

        return actionType switch
        {
            "script.toggle" => Done(_tools.ToggleScript(script.Id), "Не удалось выполнить"),
            "script.start" => Done(_tools.StartScript(script.Id), "Не удалось запустить"),
            "script.stop" => Done(_tools.StopScript(script.Id), "Не удалось остановить"),
            "script.restart" => Done(_tools.RestartScript(script.Id), "Не удалось перезапустить"),
            _ => Done(false, $"Неизвестное действие {actionType}"),
        };
    }

    private static Task<ActionResult> Done(bool ok, string? error) => Task.FromResult(new ActionResult(ok, ok ? null : error));

    public void Dispose() { }
}
