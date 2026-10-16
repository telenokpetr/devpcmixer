using DeckPanel.Core.Mic;

namespace DeckPanel.Core.Actions;

/// <summary>Действия для кнопок пульта и горячих клавиш: включить или выключить обработку микрофона, выбрать набор настроек.</summary>
public sealed class MicActionHandler : IActionHandler
{
    private readonly MicService _mic;

    public MicActionHandler(MicService mic) => _mic = mic;

    public IReadOnlyList<ActionDescriptor> Descriptors { get; } = new[]
    {
        new ActionDescriptor("micfx.toggle", "Обработка микрофона: включить или выключить", ActionCategories.Audio, "🎙️", Array.Empty<ActionParamDef>()),
        new ActionDescriptor("micfx.preset", "Обработка микрофона: набор настроек", ActionCategories.Audio, "🎛️",
            new[] { new ActionParamDef("preset", "Набор", "select", MicPresets.Names, "stream") }),
    };

    public Task<ActionResult> ExecuteAsync(string actionType, IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default)
    {
        switch (actionType)
        {
            case "micfx.toggle":
                _mic.SetEnabled(!_mic.GetState().Config.Enabled);
                return Task.FromResult(new ActionResult(true));
            case "micfx.preset":
                var name = parameters.TryGetValue("preset", out var p) ? p : "";
                return Task.FromResult(_mic.ApplyPreset(name) ? new ActionResult(true) : new ActionResult(false, $"Нет набора «{name}»"));
            default:
                return Task.FromResult(new ActionResult(false, $"Неизвестное действие {actionType}"));
        }
    }

    public void Dispose() { }
}
