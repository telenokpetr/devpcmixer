namespace DeckPanel.Core.Assistant;

public static class AssistantKinds
{
    public const string Heard = "heard";       // что услышала Ирина (фраза, обращённая к ней)
    public const string Said = "said";         // что она ответила голосом
    public const string Command = "command";   // выполненная команда
    public const string Error = "error";
    public const string Status = "status";
    public static bool IsValid(string? kind) => kind is Heard or Said or Command or Error or Status;
}

public sealed record AssistantEntry(long At, string Kind, string Text);

public sealed record AssistantState(int AgeSeconds, bool EverSeen, IReadOnlyDictionary<string, string> Info, IReadOnlyList<AssistantEntry> Entries);

/// <summary>
/// Журнал общения с голосовым помощником и его состояние. Ирина присылает события и «пульс» раз в 15 секунд;
/// панель показывает, на связи ли помощник, и последние реплики. Хранится только в памяти, без записи на диск.
/// </summary>
public sealed class AssistantLog
{
    private const int MaxEntries = 200;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _lock = new();
    private readonly List<AssistantEntry> _entries = new();
    private Dictionary<string, string> _info = new();
    private DateTimeOffset? _lastSeen;

    public AssistantLog(Func<DateTimeOffset>? now = null) => _now = now ?? (() => DateTimeOffset.UtcNow);

    public event Action<AssistantState>? Changed;

    public bool Add(string kind, string text)
    {
        text = (text ?? "").Trim();
        if (!AssistantKinds.IsValid(kind) || text.Length == 0) return false;
        if (text.Length > 300) text = text[..300];
        lock (_lock)
        {
            _entries.Add(new AssistantEntry(_now().ToUnixTimeMilliseconds(), kind, text));
            if (_entries.Count > MaxEntries) _entries.RemoveRange(0, _entries.Count - MaxEntries);
            _lastSeen = _now();
        }
        Changed?.Invoke(GetState());
        return true;
    }

    public void Beat(IReadOnlyDictionary<string, string>? info)
    {
        lock (_lock)
        {
            _lastSeen = _now();
            if (info is not null) _info = info.Take(12).ToDictionary(p => Trim(p.Key, 40), p => Trim(p.Value, 120));
        }
        Changed?.Invoke(GetState());
    }

    public AssistantState GetState(int last = 80)
    {
        lock (_lock)
        {
            var age = _lastSeen is { } seen ? (int)Math.Max(0, (_now() - seen).TotalSeconds) : int.MaxValue;
            return new AssistantState(age, _lastSeen is not null, new Dictionary<string, string>(_info), _entries.TakeLast(last).ToList());
        }
    }

    private static string Trim(string value, int max) => value.Length <= max ? value : value[..max];
}
