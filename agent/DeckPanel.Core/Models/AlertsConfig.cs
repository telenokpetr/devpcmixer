namespace DeckPanel.Core.Models;

/// <summary>Какие предупреждения показывать на планшетах. Память по умолчанию выключена: у многих ПК она занята на 90% и больше постоянно.</summary>
public sealed class AlertsConfig
{
    public bool Overheat { get; set; } = true;
    public bool Memory { get; set; }
    public bool Disk { get; set; } = true;
    public bool Update { get; set; } = true;
}
