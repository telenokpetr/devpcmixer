namespace DeckPanel.Core.Audio;

/// <summary>Кольцевой буфер сэмплов float для передачи звука между потоками захвата и вывода. При переполнении теряет самое старое.</summary>
public sealed class FloatRing
{
    private readonly float[] _buf;
    private int _read, _count;
    private long _totalWritten;
    private readonly object _lock = new();

    public FloatRing(int capacity)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _buf = new float[capacity];
    }

    public int Capacity => _buf.Length;

    public int Count { get { lock (_lock) return _count; } }

    /// <summary>Сколько сэмплов записано за всё время (включая потерянные). Позиция конца потока.</summary>
    public long WritePosition { get { lock (_lock) return _totalWritten; } }

    /// <summary>Позиция следующего сэмпла, который вернёт Read, в той же шкале, что и <see cref="WritePosition"/>.</summary>
    public long ReadPosition { get { lock (_lock) return _totalWritten - _count; } }

    public void Write(float[] src, int offset, int count)
    {
        if (count <= 0) return;
        lock (_lock)
        {
            _totalWritten += count;
            if (count >= _buf.Length)
            {
                // блок не меньше буфера: остаётся только его хвост
                offset += count - _buf.Length;
                count = _buf.Length;
                _read = 0;
                _count = 0;
            }

            var overflow = _count + count - _buf.Length;
            if (overflow > 0)
            {
                _read = (_read + overflow) % _buf.Length;
                _count -= overflow;
            }

            var write = (_read + _count) % _buf.Length;
            var first = Math.Min(count, _buf.Length - write);
            Array.Copy(src, offset, _buf, write, first);
            if (count > first) Array.Copy(src, offset + first, _buf, 0, count - first);
            _count += count;
        }
    }

    /// <summary>Читает до count сэмплов, возвращает сколько прочитано.</summary>
    public int Read(float[] dst, int offset, int count)
    {
        if (count <= 0) return 0;
        lock (_lock)
        {
            var n = Math.Min(count, _count);
            var first = Math.Min(n, _buf.Length - _read);
            Array.Copy(_buf, _read, dst, offset, first);
            if (n > first) Array.Copy(_buf, 0, dst, offset + first, n - first);
            _read = (_read + n) % _buf.Length;
            _count -= n;
            return n;
        }
    }

    /// <summary>Выбрасывает самые старые сэмплы, пока не останется не больше keep.</summary>
    public int DropOldest(int keep)
    {
        lock (_lock)
        {
            var drop = _count - Math.Max(0, keep);
            if (drop <= 0) return 0;
            _read = (_read + drop) % _buf.Length;
            _count -= drop;
            return drop;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _read = 0;
            _count = 0;
        }
    }
}
