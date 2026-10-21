namespace DeckPanel.Core.Audio;

/// <summary>Sinilink BLE framing: 7E, total length, payload, additive 16-bit checksum (big endian).</summary>
public static class SinilinkProtocol
{
    public const int MaximumVolume = 30;

    public static int ToNative(float scalar) => float.IsFinite(scalar)
        ? (int)Math.Round(Math.Clamp(scalar, 0, 1) * MaximumVolume, MidpointRounding.AwayFromZero)
        : throw new ArgumentOutOfRangeException(nameof(scalar));

    public static byte[] ReadVolume() => Frame([0x1f]);

    public static byte[] SetVolume(int volume)
    {
        if (volume is < 0 or > MaximumVolume) throw new ArgumentOutOfRangeException(nameof(volume));
        var payload = new byte[11];
        payload[0] = 0x1d;
        payload[1] = (byte)volume;
        return Frame(payload);
    }

    private static byte[] Frame(ReadOnlySpan<byte> payload)
    {
        var frame = new byte[payload.Length + 4];
        frame[0] = 0x7e;
        frame[1] = (byte)frame.Length;
        payload.CopyTo(frame.AsSpan(2));
        var sum = 0;
        foreach (var b in frame.AsSpan(0, frame.Length - 2)) sum += b;
        frame[^2] = (byte)(sum >> 8);
        frame[^1] = (byte)sum;
        return frame;
    }

    /// <summary>Parses only volume; status packets also contain pairing data which must never be logged.</summary>
    public static bool TryReadVolume(ReadOnlySpan<byte> frame, out int volume)
    {
        volume = 0;
        if (frame.Length < 5 || frame[0] != 0x7e || frame[1] != frame.Length) return false;
        var sum = 0;
        foreach (var b in frame[..^2]) sum += b;
        if ((sum & 0xffff) != ((frame[^2] << 8) | frame[^1])) return false;
        var index = frame[2] switch
        {
            0x1f when frame.Length == 16 => 5,
            0xa8 or 0xc3 when frame.Length == 15 => 6,
            _ => -1,
        };
        if (index < 0 || frame[index] > MaximumVolume) return false;
        volume = frame[index];
        return true;
    }
}

/// <summary>Bounded, fragment-tolerant decoder for BLE notifications.</summary>
public sealed class SinilinkVolumeDecoder
{
    private readonly List<byte> _buffer = new();

    public IReadOnlyList<int> Feed(ReadOnlySpan<byte> data)
    {
        var volumes = new List<int>();
        foreach (var b in data)
        {
            _buffer.Add(b);
            while (_buffer.Count >= 2)
            {
                if (_buffer[0] != 0x7e || _buffer[1] is < 5 or > 128) { _buffer.RemoveAt(0); continue; }
                var size = _buffer[1];
                if (_buffer.Count < size) break;
                var frame = _buffer.GetRange(0, size).ToArray();
                if (SinilinkProtocol.TryReadVolume(frame, out var volume)) volumes.Add(volume);
                _buffer.RemoveRange(0, size);
            }
        }
        return volumes;
    }
}
