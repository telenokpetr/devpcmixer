namespace DeckPanel.Core.Audio;

/// <summary>
/// Смеситель микса Audience: складывает потоки приложений с их коэффициентами и ограничивает сумму.
/// Не зависит от Windows: потоки захвата пишут в кольцевые буферы, вывод вызывает <see cref="Read"/>. Всё проверяется тестами.
///
/// Рассинхронизация часов. Захват и вывод тактируются разными устройствами и медленно расходятся. Буфер источника держится
/// в коридоре: при избытке самые старые сэмплы отбрасываются (редкий короткий щелчок), при нехватке источник играет тишину
/// и возвращается в эфир только после накопления запаса, чтобы не заикаться.
/// </summary>
public sealed class AudienceMixer
{
    public const int Channels = 2;

    private readonly int _sampleRate;
    private readonly int _primeSamples;
    private readonly int _maxSamples;
    private readonly int _keepSamples;
    private readonly object _lock = new();
    private readonly Dictionary<string, Source> _sources = new();

    private sealed class Source
    {
        public required FloatRing Ring;
        public float TargetGain;                       // уровень Audience, применяется сразу (плавно по блоку)
        public float CurrentGain;
        public float Comp = 1f;                        // компенсация громкости сессии, действует на текущей позиции чтения
        public float RequestedComp = 1f;
        public bool CompKnown;
        public readonly Queue<(long Position, float Value)> PendingComp = new();
        public bool Primed;
        public float Peak;
    }

    /// <summary>Через сколько звука после смены громкости сессии захваченный звук реально становится тише: Windows применяет её за ~60 мс.</summary>
    private const int CompDelayUpMs = 110;   // громкость упала, усиление растёт: лучше опоздать (провал), чем успеть раньше (всплеск)
    private const int CompDelayDownMs = 20;  // громкость выросла, усиление падает: лучше успеть раньше


    public AudienceMixer(int sampleRate = 48000)
    {
        _sampleRate = sampleRate;
        _primeSamples = sampleRate * Channels * 40 / 1000;   // запас перед началом воспроизведения: 40 мс
        _keepSamples = sampleRate * Channels * 60 / 1000;    // после обрезки оставляем 60 мс
        _maxSamples = sampleRate * Channels * 150 / 1000;    // больше 150 мс накапливаться не должно
    }

    public int SampleRate => _sampleRate;

    public IReadOnlyCollection<string> SourceKeys { get { lock (_lock) return _sources.Keys.ToList(); } }

    /// <summary>Буфер источника: в него пишет поток захвата. Создаётся при первом обращении.</summary>
    public FloatRing Ring(string key)
    {
        lock (_lock)
        {
            if (!_sources.TryGetValue(key, out var s))
                _sources[key] = s = new Source { Ring = new FloatRing(_sampleRate * Channels) };
            return s.Ring;
        }
    }

    /// <summary>Усиление источника целиком, без компенсации (компенсация остаётся 1).</summary>
    public void SetGain(string key, float gain) => SetLevel(key, gain);

    /// <summary>Уровень Audience: действует сразу, плавно в пределах блока.</summary>
    public void SetLevel(string key, float level)
    {
        lock (_lock)
        {
            Ring(key);
            _sources[key].TargetGain = Math.Clamp(level, 0f, AudienceMath.MaxGain);
        }
    }

    /// <summary>
    /// Компенсация громкости сессии приложения. Захваченный звук меняется не мгновенно, а через ~60 мс после смены громкости
    /// и вдобавок ждёт в буфере. Поэтому новое значение привязывается к позиции в потоке, а не ко времени: если применить его сразу,
    /// старый звук получит новое усиление (при Creator mute это до миллиона раз, то есть громкий всплеск в эфир).
    /// Первое значение источника действует сразу.
    /// </summary>
    public void SetCompensation(string key, float compensation)
    {
        var value = Math.Clamp(compensation, 0f, AudienceMath.MaxGain);
        Source s;
        lock (_lock)
        {
            Ring(key);
            s = _sources[key];
        }
        lock (s.PendingComp)
        {
            if (!s.CompKnown)
            {
                s.CompKnown = true;
                s.RequestedComp = s.Comp = value;
                return;
            }
            if (value == s.RequestedComp) return;
            var delayMs = value > s.RequestedComp ? CompDelayUpMs : CompDelayDownMs;
            var position = s.Ring.WritePosition + (long)_sampleRate * Channels * delayMs / 1000;
            s.PendingComp.Enqueue((position, value));
            s.RequestedComp = value;
        }
    }

    public void Remove(string key)
    {
        lock (_lock) _sources.Remove(key);
    }

    /// <summary>Пик источника по последнему блоку после применения коэффициента, 0..1 и выше.</summary>
    public float PeakOf(string key)
    {
        lock (_lock) return _sources.TryGetValue(key, out var s) ? s.Peak : 0f;
    }

    /// <summary>Заполняет буфер смесью всех источников. Всегда возвращает count: вывод не должен голодать.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        // Обнуляем поэлементно. NAudio передаёт сюда float[], который на самом деле байтовый массив (WaveBuffer),
        // и Array.Clear/Span.Clear считали бы count байтами: остальное осталось бы мусором от прошлого вызова.
        for (var i = 0; i < count; i++) buffer[offset + i] = 0f;

        List<Source> sources;
        lock (_lock) sources = _sources.Values.ToList();

        if (sources.Count > 0)
        {
            var scratch = new float[count];
            foreach (var s in sources) MixOne(s, buffer, offset, scratch, count);
        }

        for (var i = 0; i < count; i++) buffer[offset + i] = AudienceMath.Limit(buffer[offset + i]);
        return count;
    }

    private void MixOne(Source s, float[] output, int offset, float[] scratch, int count)
    {
        // удерживаем коридор буфера
        if (s.Ring.Count > _maxSamples) s.Ring.DropOldest(_keepSamples);

        if (!s.Primed)
        {
            if (s.Ring.Count < _primeSamples)
            {
                s.Peak = 0;
                return;
            }
            s.Primed = true;
        }

        var startPosition = s.Ring.ReadPosition;
        var got = s.Ring.Read(scratch, 0, count);
        if (got < count) s.Primed = false; // нехватка: следующий раз ждём запас

        // уровень меняется плавно по блоку без щелчков; компенсация переключается на своей позиции в потоке
        var from = s.CurrentGain;
        var to = s.TargetGain;
        var frames = Math.Max(1, got / Channels);
        float peak = 0;
        lock (s.PendingComp)
        {
            for (var i = 0; i < got; i++)
            {
                while (s.PendingComp.Count > 0 && s.PendingComp.Peek().Position <= startPosition + i)
                    s.Comp = s.PendingComp.Dequeue().Value;
                var t = (float)(i / Channels + 1) / frames;
                var gain = (from + (to - from) * t) * s.Comp;
                var v = scratch[i] * gain;
                output[offset + i] += v;
                var a = Math.Abs(v);
                if (a > peak) peak = a;
            }
        }
        s.CurrentGain = to;
        s.Peak = peak;
    }
}
