using DeckPanel.Core.Mic;

namespace DeckPanel.Tests;

public class MicDspTests
{
    private const int Rate = MicChain.SampleRate;

    private static float[] Sine(double hz, double db, double seconds)
    {
        var amp = DspMath.DbToLinear(db);
        var data = new float[(int)(seconds * Rate)];
        for (var i = 0; i < data.Length; i++) data[i] = (float)(amp * Math.Sin(2 * Math.PI * hz * i / Rate));
        return data;
    }

    private static float[] Noise(double rms, double seconds, int seed = 1)
    {
        var rnd = new Random(seed);
        var data = new float[(int)(seconds * Rate)];
        // равномерный шум с СКЗ = amp/sqrt(3)
        var amp = rms * Math.Sqrt(3);
        for (var i = 0; i < data.Length; i++) data[i] = (float)((rnd.NextDouble() * 2 - 1) * amp);
        return data;
    }

    private static double RmsDb(float[] data, int from, int count)
    {
        double sum = 0;
        for (var i = from; i < from + count; i++) sum += data[i] * data[i];
        return DspMath.LinearToDb(Math.Sqrt(sum / count));
    }

    private static double TailDb(float[] data) => RmsDb(data, data.Length / 2, data.Length / 2);

    // ------------------------------------------------------------------ фильтры

    [Fact]
    public void Peak_filter_boosts_its_frequency_and_leaves_others()
    {
        var f = new Biquad(BiquadType.Peak, 1000, 6, 1, Rate);
        var at1k = Sine(1000, -20, 1); for (var i = 0; i < at1k.Length; i++) at1k[i] = f.Process(at1k[i]);
        f.Reset();
        var at100 = Sine(100, -20, 1); for (var i = 0; i < at100.Length; i++) at100[i] = f.Process(at100[i]);

        Assert.InRange(TailDb(at1k) - (-20 - 3.01), 5.5, 6.5);   // +6 дБ
        Assert.InRange(TailDb(at100) - (-20 - 3.01), -0.5, 0.5);  // не тронуто
    }

    [Fact]
    public void High_pass_cuts_rumble_and_keeps_voice()
    {
        var f = new Biquad(BiquadType.HighPass, 80, 0, 0.707, Rate);
        var rumble = Sine(20, -20, 1); for (var i = 0; i < rumble.Length; i++) rumble[i] = f.Process(rumble[i]);
        f.Reset();
        var voice = Sine(1000, -20, 1); for (var i = 0; i < voice.Length; i++) voice[i] = f.Process(voice[i]);

        Assert.True(TailDb(rumble) < -20 - 3.01 - 20, $"грохот {TailDb(rumble):0.0} дБ");
        Assert.InRange(TailDb(voice) - (-20 - 3.01), -0.3, 0.3);
    }

    [Fact]
    public void Shelves_boost_the_right_end_of_the_spectrum()
    {
        var low = new Biquad(BiquadType.LowShelf, 120, 8, 0.707, Rate);
        var high = new Biquad(BiquadType.HighShelf, 8000, 8, 0.707, Rate);
        var bass = Sine(40, -20, 1); for (var i = 0; i < bass.Length; i++) bass[i] = low.Process(bass[i]);
        var treble = Sine(14000, -20, 1); for (var i = 0; i < treble.Length; i++) treble[i] = high.Process(treble[i]);
        Assert.InRange(TailDb(bass) - (-20 - 3.01), 7, 8.5);
        Assert.InRange(TailDb(treble) - (-20 - 3.01), 7, 8.5);
    }

    // ------------------------------------------------------------------ динамика

    [Fact]
    public void Gate_silences_background_noise_but_passes_speech_level()
    {
        var gate = new NoiseGate(Rate) { ThresholdDb = -40, RangeDb = -60, HoldMs = 50, ReleaseMs = 50 };
        var noise = Noise(DspMath.DbToLinear(-60), 1);
        for (var i = 0; i < noise.Length; i++) noise[i] = gate.Process(noise[i]);
        var speech = Sine(300, -15, 1);
        for (var i = 0; i < speech.Length; i++) speech[i] = gate.Process(speech[i]);

        Assert.True(TailDb(noise) < -60 - 20, $"шум после гейта {TailDb(noise):0.0} дБ"); // приглушён сильнее чем на 20 дБ
        Assert.InRange(TailDb(speech) - (-15 - 3.01), -0.5, 0.5);
        Assert.True(gate.IsOpen);
    }

    [Fact]
    public void Compressor_reduces_a_loud_signal_by_the_ratio()
    {
        var comp = new Compressor(Rate) { ThresholdDb = -18, Ratio = 4, AttackMs = 2, ReleaseMs = 50, KneeDb = 0 };
        var loud = Sine(500, -6, 1.5);
        for (var i = 0; i < loud.Length; i++) loud[i] = comp.Process(loud[i]);

        // пик -6 дБ при пороге -18 и отношении 4:1 даёт -18 + 12/4 = -15 дБ; усреднённо по периоду допуск шире
        var peak = DspMath.LinearToDb(loud.Skip(loud.Length / 2).Max(Math.Abs));
        Assert.InRange(peak, -16.5, -13.5);
        Assert.True(comp.GainReductionDb > 6);
    }

    [Fact]
    public void Compressor_leaves_quiet_signals_alone()
    {
        var comp = new Compressor(Rate) { ThresholdDb = -18, Ratio = 4, KneeDb = 0 };
        var quiet = Sine(500, -40, 1);
        for (var i = 0; i < quiet.Length; i++) quiet[i] = comp.Process(quiet[i]);
        Assert.InRange(TailDb(quiet) - (-40 - 3.01), -0.3, 0.3);
    }

    [Fact]
    public void Limiter_never_exceeds_the_ceiling()
    {
        var limiter = new Limiter(Rate) { CeilingDb = -6 };
        var loud = Sine(300, 6, 1); // сигнал выше полной шкалы
        for (var i = 0; i < loud.Length; i++) loud[i] = limiter.Process(loud[i]);
        Assert.True(loud.Max(Math.Abs) <= DspMath.DbToLinear(-6) + 1e-4);
    }

    // ------------------------------------------------------------------ шумоподавление

    [Fact]
    public void Denoiser_reduces_steady_background_noise()
    {
        var dn = new Denoiser { Strength = 0.8 };
        var noise = Noise(0.02, 3);
        var before = TailDb(noise);
        for (var i = 0; i < noise.Length; i++) noise[i] = dn.Process(noise[i]);
        Assert.True(TailDb(noise) < before - 8, $"шум {before:0.0} → {TailDb(noise):0.0} дБ");
    }

    [Fact]
    public void Denoiser_keeps_a_voice_like_tone_over_learned_noise()
    {
        var dn = new Denoiser { Strength = 0.6 };
        var noise = Noise(0.01, 2);                    // сначала пауза с одним шумом: фон запоминается
        for (var i = 0; i < noise.Length; i++) noise[i] = dn.Process(noise[i]);

        var tone = Sine(800, -12, 1);
        var bg = Noise(0.01, 1, seed: 7);
        for (var i = 0; i < tone.Length; i++) tone[i] = dn.Process(tone[i] + bg[i]);
        Assert.True(TailDb(tone) > -12 - 3.01 - 4, $"тон после подавления {TailDb(tone):0.0} дБ");
    }

    [Fact]
    public void Denoiser_output_is_finite_and_stays_bounded()
    {
        var dn = new Denoiser { Strength = 1 };
        var data = Noise(0.3, 1);
        for (var i = 0; i < data.Length; i++) data[i] = dn.Process(data[i]);
        Assert.All(data, v => Assert.True(float.IsFinite(v) && Math.Abs(v) < 2));
    }

    // ------------------------------------------------------------------ цепочка и настройки

    [Fact]
    public void Default_chain_is_transparent_for_voice_frequencies()
    {
        var chain = new MicChain();
        var voice = Sine(1000, -20, 1);
        chain.Process(voice, 0, voice.Length);
        Assert.InRange(TailDb(voice) - (-20 - 3.01), -0.3, 0.3);
    }

    [Fact]
    public void Gains_apply_and_limiter_protects_the_output()
    {
        var chain = new MicChain();
        chain.Configure(new MicConfig { InputGainDb = 24, OutputGainDb = 24, Limiter = new LimiterConfig { Enabled = true, CeilingDb = -3 } });
        var data = Sine(1000, -10, 0.5);
        chain.Process(data, 0, data.Length);
        Assert.True(data.Max(Math.Abs) <= DspMath.DbToLinear(-3) + 1e-4);
        Assert.True(chain.Meters.InputDb > 0);   // вход после усиления превысил полную шкалу
    }

    [Fact]
    public void Invalid_settings_are_clamped_and_never_produce_nan()
    {
        var chain = new MicChain();
        var bad = new MicConfig
        {
            InputGainDb = double.NaN, OutputGainDb = 1000, HighPassHz = -5,
            Compressor = new CompressorConfig { Enabled = true, Ratio = 0, ThresholdDb = 50, AttackMs = -1 },
            Gate = new GateConfig { Enabled = true, ThresholdDb = double.PositiveInfinity },
            Eq = new EqConfig { Enabled = true, MidHz = 0, MidQ = 0, LowDb = 99 },
        };
        chain.Configure(bad);
        var data = Noise(0.1, 0.5);
        chain.Process(data, 0, data.Length);
        Assert.All(data, v => Assert.True(float.IsFinite(v) && Math.Abs(v) <= 1f));
    }

    [Fact]
    public void Presets_keep_devices_and_switch_the_processing()
    {
        var current = new MicConfig { Enabled = true, OutputDeviceId = "dev", InputDeviceId = "mic", InputGainDb = 3 };
        var stream = MicPresets.Apply(current, "stream");
        Assert.True(stream.Enabled);
        Assert.Equal("dev", stream.OutputDeviceId);
        Assert.Equal("mic", stream.InputDeviceId);
        Assert.Equal(3, stream.InputGainDb);
        Assert.True(stream.Denoise.Enabled && stream.Compressor.Enabled && stream.Gate.Enabled);
        Assert.Equal("stream", stream.Preset);

        var clean = MicPresets.Apply(stream, "clean");
        Assert.False(clean.Denoise.Enabled || clean.Compressor.Enabled || clean.Gate.Enabled || clean.Eq.Enabled);
        Assert.All(MicPresets.Names, n => Assert.False(string.IsNullOrEmpty(MicPresets.Title(n))));
    }

    [Fact]
    public void Config_survives_a_json_round_trip()
    {
        var cfg = MicPresets.Apply(new MicConfig { Enabled = true }, "podcast");
        var copy = cfg.Clone();
        Assert.Equal(cfg.Eq.LowDb, copy.Eq.LowDb);
        Assert.Equal(cfg.Compressor.Ratio, copy.Compressor.Ratio);
        Assert.NotSame(cfg.Eq, copy.Eq);
    }
}
