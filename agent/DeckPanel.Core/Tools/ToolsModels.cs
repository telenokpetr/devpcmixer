namespace DeckPanel.Core.Tools;

/// <summary>Скрипт или программа, которой управляет DeckPanel: запуск, остановка, автозапуск вместе с агентом.</summary>
public sealed class ScriptEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Args { get; set; } = "";
    public bool AutoStart { get; set; }
}

public sealed class AutoClickerConfig
{
    public int IntervalMs { get; set; } = 100;
    public string Button { get; set; } = "left";
}

/// <summary>Глобальная горячая клавиша, запускающая любое действие DeckPanel (то же, что кнопка пульта).</summary>
public sealed class HotkeyBinding
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Keys { get; set; } = "";
    public string ActionType { get; set; } = "";
    public Dictionary<string, string> Params { get; set; } = new();
}

public sealed class ToolsConfig
{
    public List<ScriptEntry> Scripts { get; set; } = new();
    public AutoClickerConfig AutoClicker { get; set; } = new();
    public List<HotkeyBinding> Hotkeys { get; set; } = new();
}

// ----------------------------------------------------------------- состояние для панели

public sealed record ScriptState(
    string Id, string Name, string Path, string Kind, bool Running, int? Pid, bool AutoStart, bool Missing, string Args);

/// <summary>Скрипт AutoHotkey, который уже запущен не из DeckPanel (например, из автозагрузки Windows) и ещё не добавлен в список.</summary>
public sealed record DetectedScript(string Name, string Path, int Pid);

public sealed record AutoClickerState(bool Running, int IntervalMs, string Button, long Clicks);

public sealed record HotkeyState(string Id, string Keys, string ActionType, IReadOnlyDictionary<string, string> Params, bool Registered, string? Error);

public sealed record ToolsState(
    IReadOnlyList<ScriptState> Scripts,
    IReadOnlyList<DetectedScript> Detected,
    AutoClickerState AutoClicker,
    IReadOnlyList<HotkeyState> Hotkeys,
    bool ScriptEngineAvailable,
    string? Notice = null);

// ----------------------------------------------------------------- абстракции для Windows

/// <summary>Запуск и остановка скриптов. Реализация для Windows знает про AutoHotkey, PowerShell и пакетные файлы.</summary>
public interface IScriptRunner : IDisposable
{
    /// <summary>Расширения, которые умеет запускать эта реализация.</summary>
    IReadOnlyList<string> SupportedExtensions { get; }

    /// <summary>Запускает скрипт. Возвращает pid или null с пояснением в error.</summary>
    int? Start(string path, string args, out string? error);

    bool Stop(int pid);

    /// <summary>Запущенные сейчас процессы со скриптами (AutoHotkey): путь скрипта и pid.</summary>
    IReadOnlyList<(string Path, int Pid)> FindRunning();

    bool IsRunning(int pid);
}

public interface IMouseClicker
{
    /// <summary>Один щелчок мыши в текущем положении курсора: left, right или middle.</summary>
    void Click(string button);
}

public interface IHotkeyBackend : IDisposable
{
    /// <summary>Регистрирует глобальное сочетание. false, если оно занято другой программой.</summary>
    bool Register(int id, uint modifiers, uint virtualKey);

    void UnregisterAll();

    event Action<int>? Pressed;
}
