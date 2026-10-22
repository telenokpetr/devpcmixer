namespace DeckPanel.Core.Alerts;

public static class AlertLevels
{
    public const string Info = "info";
    public const string Warning = "warning";
    public const string Critical = "critical";
    public static bool IsValid(string? level) => level is Info or Warning or Critical;
}

public sealed record AlertItem(string Id, string Level, string Title, string Text, long At);

/// <summary>
/// Важные события для планшета. Один и тот же ключ не повторяется, пока не пройдёт пауза: перегрев не должен звенеть каждую секунду.
/// Без ключа предупреждение показывается всегда (например, напоминание от Ирины).
/// </summary>
public sealed class AlertService
{
    private readonly Func<DateTimeOffset> _now;
    private readonly Dictionary<string, DateTimeOffset> _last = new();
    private readonly object _lock = new();

    public AlertService(Func<DateTimeOffset>? now = null) => _now = now ?? (() => DateTimeOffset.UtcNow);

    public event Action<AlertItem>? Raised;

    /// <summary>Уведомления подтверждены (отключены): планшеты убирают знак и баннеры.</summary>
    public event Action? Acknowledged;

    /// <summary>Сколько важных уведомлений ждёт подтверждения. Нужно, чтобы «отключи уведомление» отвечало честно.</summary>
    public int Pending { get { lock (_lock) return _pending; } }
    private int _pending;

    public void Acknowledge()
    {
        lock (_lock) _pending = 0;
        Acknowledged?.Invoke();
    }

    public AlertItem? Raise(string level, string title, string text, string? key = null, TimeSpan? cooldown = null)
    {
        if (!AlertLevels.IsValid(level)) level = AlertLevels.Info;
        title = Trim(title, 80); text = Trim(text, 300);
        if (title.Length == 0 && text.Length == 0) return null;
        var now = _now();
        if (key is not null)
        {
            lock (_lock)
            {
                if (_last.TryGetValue(key, out var previous) && now - previous < (cooldown ?? TimeSpan.FromMinutes(10))) return null;
                _last[key] = now;
            }
        }
        var item = new AlertItem(Guid.NewGuid().ToString("N"), level, title, text, now.ToUnixTimeMilliseconds());
        if (level != AlertLevels.Info) lock (_lock) _pending++;
        Raised?.Invoke(item);
        return item;
    }

    private static string Trim(string? value, int max)
    {
        value = (value ?? "").Trim();
        return value.Length <= max ? value : value[..max];
    }
}
