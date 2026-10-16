namespace DeckPanel.Core.Mic;

/// <summary>
/// Цепочка обработки микрофона: усиление на входе, фильтр низких частот, шумоподавление, гейт, эквалайзер, компрессор,
/// усиление на выходе, ограничитель. Настройки можно менять на ходу из другого потока (применяются целиком по блоку).
/// </summary>
public sealed class MicChain
{
    public const int SampleRate = 48000;

    private readonly Biquad _highPass = new(BiquadType.HighPass, 80, 0, 0.707, SampleRate);
    private readonly Biquad _low = new(BiquadType.LowShelf, 120, 0, 0.707, SampleRate);
    private readonly Biquad _mid = new(BiquadType.Peak, 1500, 0, 1, SampleRate);
    private readonly Biquad _high = new(BiquadType.HighShelf, 8000, 0, 0.707, SampleRate);
    private readonly Denoiser _denoiser = new();
    private readonly NoiseGate _gate = new(SampleRate);
    private readonly Compressor _compressor = new(SampleRate);
    private readonly Limiter _limiter = new(SampleRate);
    private readonly object _lock = new();
    private MicConfig _cfg = new();
    private double _inPeak, _outPeak;

    public MicChain() => Configure(new MicConfig());

    public void Configure(MicConfig config)
    {
        var c = config.Clone();
        c.Clamp();
        lock (_lock)
        {
            _cfg = c;
            _highPass.Set(BiquadType.HighPass, c.HighPassHz, 0, 0.707, SampleRate);
            _low.Set(BiquadType.LowShelf, 120, c.Eq.LowDb, 0.707, SampleRate);
            _mid.Set(BiquadType.Peak, c.Eq.MidHz, c.Eq.MidDb, c.Eq.MidQ, SampleRate);
            _high.Set(BiquadType.HighShelf, 8000, c.Eq.HighDb, 0.707, SampleRate);
            _denoiser.Strength = c.Denoise.Strength;
            _gate.ThresholdDb = c.Gate.ThresholdDb; _gate.AttackMs = c.Gate.AttackMs; _gate.HoldMs = c.Gate.HoldMs;
            _gate.ReleaseMs = c.Gate.ReleaseMs; _gate.RangeDb = c.Gate.RangeDb;
            _compressor.ThresholdDb = c.Compressor.ThresholdDb; _compressor.Ratio = c.Compressor.Ratio; _compressor.AttackMs = c.Compressor.AttackMs;
            _compressor.ReleaseMs = c.Compressor.ReleaseMs; _compressor.KneeDb = c.Compressor.KneeDb; _compressor.MakeupDb = c.Compressor.MakeupDb;
            _limiter.CeilingDb = c.Limiter.CeilingDb;
        }
    }

    /// <summary>Обрабатывает блок на месте.</summary>
    public void Process(float[] block, int offset, int count)
    {
        MicConfig c;
        lock (_lock) c = _cfg;
        var inGain = DspMath.DbToLinear(c.InputGainDb);
        var outGain = DspMath.DbToLinear(c.OutputGainDb);
        double inPeak = 0, outPeak = 0;

        for (var i = offset; i < offset + count; i++)
        {
            var x = block[i] * inGain;
            inPeak = Math.Max(inPeak, Math.Abs(x));
            if (c.HighPass) x = _highPass.Process(x);
            if (c.Denoise.Enabled) x = _denoiser.Process(x);
            if (c.Gate.Enabled) x = _gate.Process(x);
            if (c.Eq.Enabled) x = _high.Process(_mid.Process(_low.Process(x)));
            if (c.Compressor.Enabled) x = _compressor.Process(x);
            x *= outGain;
            if (c.Limiter.Enabled) x = _limiter.Process(x);
            else x = Math.Clamp(x, -1f, 1f);
            if (!float.IsFinite(x)) x = 0;
            block[i] = x;
            outPeak = Math.Max(outPeak, Math.Abs(x));
        }

        // пик за блок с плавным спадом, чтобы индикатор не дёргался
        _inPeak = Math.Max(inPeak, _inPeak * 0.92);
        _outPeak = Math.Max(outPeak, _outPeak * 0.92);
    }

    public MicMeters Meters
    {
        get
        {
            MicConfig c;
            lock (_lock) c = _cfg;
            return new MicMeters(DspMath.LinearToDb(_inPeak), DspMath.LinearToDb(_outPeak),
                c.Compressor.Enabled ? _compressor.GainReductionDb : 0, !c.Gate.Enabled || _gate.IsOpen);
        }
    }
}
