namespace DeckPanel.Core.Actions;

/// <summary>
/// Обработчик действий определённой категории (горячие клавиши, OBS, медиа, аудио, система).
/// </summary>
public interface IActionHandler : IDisposable
{
    IReadOnlyList<ActionDescriptor> Descriptors { get; }
    Task<ActionResult> ExecuteAsync(string actionType, IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default);
}
