using System.Collections.Concurrent;

namespace DeckPanel.Agent.Server;

/// <summary>Короткое хранилище голосовых реплик: планшет скачивает WAV по идентификатору, через несколько минут файл удаляется.</summary>
internal sealed class SpeechStore
{
    internal const int MaxBytes = 8 * 1024 * 1024;
    private const int MaxClips = 8;
    private readonly ConcurrentDictionary<string, (byte[] Data, DateTimeOffset At)> _clips = new();
    private readonly Func<DateTimeOffset> _now;

    public SpeechStore(Func<DateTimeOffset>? now = null) => _now = now ?? (() => DateTimeOffset.UtcNow);

    public string Add(byte[] data)
    {
        var now = _now();
        foreach (var old in _clips.Where(c => now - c.Value.At > TimeSpan.FromMinutes(5)).Select(c => c.Key).ToList()) _clips.TryRemove(old, out _);
        while (_clips.Count >= MaxClips && _clips.OrderBy(c => c.Value.At).Select(c => c.Key).FirstOrDefault() is { } oldest) _clips.TryRemove(oldest, out _);
        var id = Guid.NewGuid().ToString("N");
        _clips[id] = (data, now);
        return id;
    }

    public byte[]? Get(string id) => _clips.TryGetValue(id, out var clip) ? clip.Data : null;

    public static bool LooksLikeWav(byte[] data) => data.Length > 44 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F';
}
