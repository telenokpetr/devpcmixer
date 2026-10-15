using System.Text;

namespace DeckPanel.Agent.Logging;

/// <summary>
/// Журнал агента в файл: %AppData%\DeckPanel\logs\agent-ГГГГ-ММ-ДД.log. Агент работает в фоне без окна, поэтому вывод в консоль
/// никто не видит. Файл на каждый день, хранится 14 дней. Пишется всё от уровня Information (с --verbose и logLevel=Debug подробнее),
/// включая необработанные исключения: их причина иначе пропадала бы вместе с процессом.
/// </summary>
internal sealed class FileLoggerProvider : ILoggerProvider
{
    public const int KeepDays = 14;
    private readonly string _dir;
    private readonly object _lock = new();
    private StreamWriter? _writer;
    private string _writerDay = "";

    public FileLoggerProvider(string dir)
    {
        _dir = dir;
        try
        {
            Directory.CreateDirectory(dir);
            Cleanup();
        }
        catch (Exception) { /* без журнала агент работает как раньше */ }
    }

    public string Directory_ => _dir;

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    internal void Write(LogLevel level, string category, string message, Exception? ex)
    {
        try
        {
            var now = DateTime.Now;
            var sb = new StringBuilder();
            sb.Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(' ').Append(Tag(level)).Append(' ').Append(ShortCategory(category)).Append(": ").Append(message);
            if (ex is not null) sb.AppendLine().Append(ex);

            lock (_lock)
            {
                var day = now.ToString("yyyy-MM-dd");
                if (_writer is null || day != _writerDay)
                {
                    _writer?.Dispose();
                    // FileShare.ReadWrite: файл можно читать, пока агент пишет в него
                    var stream = new FileStream(Path.Combine(_dir, $"agent-{day}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    _writer = new StreamWriter(stream, new UTF8Encoding(true)) { AutoFlush = true };
                    _writerDay = day;
                }
                _writer.WriteLine(sb.ToString());
            }
        }
        catch (Exception) { /* журнал не должен ронять агент */ }
    }

    private static string Tag(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "CRT",
        _ => "???",
    };

    private static string ShortCategory(string category) => category.StartsWith("DeckPanel.", StringComparison.Ordinal) ? category["DeckPanel.".Length..] : category;

    private void Cleanup()
    {
        var limit = DateTime.Now.AddDays(-KeepDays);
        foreach (var file in Directory.GetFiles(_dir, "agent-*.log"))
        {
            try { if (File.GetLastWriteTime(file) < limit) File.Delete(file); }
            catch (Exception) { }
        }
    }

    public void Dispose()
    {
        lock (_lock) { _writer?.Dispose(); _writer = null; }
    }

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerProvider _provider;
        private readonly string _category;

        public FileLogger(FileLoggerProvider provider, string category)
        {
            _provider = provider;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            _provider.Write(logLevel, _category, formatter(state, exception), exception);
        }
    }
}
