namespace DeckPanel.Core.Models;

/// <summary>
/// Общий вид часов и темы: хранится в агенте и применяется на всех устройствах (панель, Lite, планшет).
/// Значения проверяются по списку, чтобы чужое устройство не подсунуло произвольную строку.
/// </summary>
public sealed class AppearanceConfig
{
    public string Scheme { get; set; } = "studio";
    public string SaverStyle { get; set; } = "theme";
    public string Numerals { get; set; } = "";             // пусто: цифры выбираются по умолчанию для часов
    public bool AnimatedBg { get; set; } = true;

    public static readonly string[] SaverStyles = { "classic", "steampunk", "theme" };
    public static readonly string[] NumeralKinds = { "", "roman", "arabic" };

    public static AppearanceConfig Validate(AppearanceConfig value)
    {
        // Название темы: строчные латинские буквы, цифры и дефис, чтобы оно безопасно попало в атрибут data-theme
        if (string.IsNullOrEmpty(value.Scheme) || value.Scheme.Length > 24 || value.Scheme.Any(c => !(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')))
            throw new ArgumentException("Недопустимое название темы");
        if (!SaverStyles.Contains(value.SaverStyle)) throw new ArgumentException("Недопустимый вид часов");
        if (!NumeralKinds.Contains(value.Numerals)) throw new ArgumentException("Недопустимые цифры на циферблате");
        return value;
    }
}
