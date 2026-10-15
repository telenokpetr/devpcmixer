using DeckPanel.Core.Audio;

namespace DeckPanel.Tests;

public class AudienceMathTests
{
    [Theory]
    [InlineData(100, false, 1.0, false, 1f)]        // всё на максимуме: усиление единица
    [InlineData(100, false, 0.5, false, 4f)]        // Creator на 50% даёт амплитуду 0,25: компенсируем в четыре раза
    [InlineData(100, false, 0.2, false, 25f)]
    [InlineData(50, false, 1.0, false, 0.25f)]      // Audience на 50% даёт амплитуду 0,25
    [InlineData(50, false, 0.5, false, 1f)]         // обе половинки взаимно сокращаются
    [InlineData(0, false, 1.0, false, 0f)]
    public void Gain_compensates_the_session_volume(double audience, bool audienceMuted, double session, bool sessionMuted, float expected) =>
        Assert.Equal(expected, AudienceMath.Gain(audience, audienceMuted, session, sessionMuted), 4);

    [Fact]
    public void Muted_audience_or_muted_session_gives_silence()
    {
        Assert.Equal(0f, AudienceMath.Gain(100, audienceMuted: true, 1.0, sessionMuted: false));
        Assert.Equal(0f, AudienceMath.Gain(100, audienceMuted: false, 1.0, sessionMuted: true)); // захват молчит, восстановить нечего
        Assert.Equal(0f, AudienceMath.Gain(100, false, 0.0, false));
    }

    [Fact]
    public void Gain_is_capped()
    {
        Assert.Equal(AudienceMath.MaxGain, AudienceMath.Gain(100, false, 0.0001, false));
        // громкость 0,001 лежит ровно на пределе (с точностью float), а ниже предел уже режет усиление
        Assert.InRange(AudienceMath.Gain(100, false, AudienceMath.CreatorSilentVolume, false), 999_000f, AudienceMath.MaxGain);
    }

    [Fact]
    public void Silent_creator_volume_keeps_a_recoverable_signal()
    {
        // Creator «выключен» громкостью 0,001: слушатель не слышит, а Audience восстанавливает полный уровень
        var captured = 0.5 * AudienceMath.Amplitude(AudienceMath.CreatorSilentVolume);
        var restored = captured * AudienceMath.Gain(100, false, AudienceMath.CreatorSilentVolume, false);

        Assert.True(captured < 1e-6);
        Assert.Equal(0.5, restored, 6);
    }

    [Fact]
    public void Round_trip_restores_the_audience_level_for_every_creator_level()
    {
        // свойство: захват (сигнал × амплитуда сессии) × усиление = сигнал × амплитуда уровня Audience
        const double signal = 0.4;
        foreach (var session in new[] { 1.0, 0.8, 0.5, 0.25, 0.1, 0.05, 0.01, 0.002 })
        foreach (var audience in new[] { 100.0, 80, 50, 25, 10, 1 })
        {
            var captured = signal * AudienceMath.Amplitude(session);
            var output = captured * AudienceMath.Gain(audience, false, session, false);
            Assert.Equal(signal * AudienceMath.Amplitude(audience / 100.0), output, 6); // усиление хранится во float
        }
    }

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(0.5, 0.25)]
    [InlineData(1.0, 1.0)]
    [InlineData(2.0, 1.0)]
    [InlineData(-1.0, 0.0)]
    public void Amplitude_is_the_square_of_the_slider(double scalar, double expected) =>
        Assert.Equal(expected, AudienceMath.Amplitude(scalar), 9);

    [Theory]
    [InlineData(0f)] [InlineData(0.3f)] [InlineData(-0.9f)] [InlineData(0.9f)]
    public void Limiter_does_not_touch_quiet_signals(float x) =>
        Assert.Equal(x, AudienceMath.Limit(x));

    [Theory]
    [InlineData(1.0f)] [InlineData(1.5f)] [InlineData(10f)] [InlineData(1e6f)] [InlineData(float.PositiveInfinity)]
    public void Limiter_never_exceeds_full_scale_and_is_symmetric(float x)
    {
        var y = AudienceMath.Limit(x);

        Assert.InRange(y, 0.9f, 1.0f);
        Assert.Equal(-y, AudienceMath.Limit(-x));
    }

    [Fact]
    public void Limiter_is_monotonic()
    {
        var previous = -1f;
        for (var x = 0f; x <= 5f; x += 0.01f)
        {
            var y = AudienceMath.Limit(x);
            Assert.True(y >= previous);
            previous = y;
        }
    }

    [Fact]
    public void Limiter_turns_nan_into_silence() => Assert.Equal(0f, AudienceMath.Limit(float.NaN));
}

public class FloatRingTests
{
    private static float[] Seq(int from, int count) => Enumerable.Range(from, count).Select(i => (float)i).ToArray();

    [Fact]
    public void Samples_come_out_in_the_order_they_went_in()
    {
        var ring = new FloatRing(10);
        ring.Write(Seq(1, 4), 0, 4);
        var dst = new float[4];

        Assert.Equal(4, ring.Read(dst, 0, 4));
        Assert.Equal(Seq(1, 4), dst);
        Assert.Equal(0, ring.Count);
    }

    [Fact]
    public void Reading_more_than_available_returns_what_is_there()
    {
        var ring = new FloatRing(10);
        ring.Write(Seq(1, 3), 0, 3);
        var dst = new float[8];

        Assert.Equal(3, ring.Read(dst, 0, 8));
    }

    [Fact]
    public void The_ring_wraps_around_correctly()
    {
        var ring = new FloatRing(6);
        var dst = new float[6];
        ring.Write(Seq(1, 4), 0, 4);
        ring.Read(dst, 0, 3);                 // осталась 4, указатель чтения сдвинут
        ring.Write(Seq(10, 4), 0, 4);         // запись переходит через конец

        Assert.Equal(5, ring.Count);
        Assert.Equal(5, ring.Read(dst, 0, 5));
        Assert.Equal(new float[] { 4, 10, 11, 12, 13 }, dst.Take(5));
    }

    [Fact]
    public void Overflow_drops_the_oldest_samples()
    {
        var ring = new FloatRing(5);
        ring.Write(Seq(1, 4), 0, 4);
        ring.Write(Seq(5, 3), 0, 3);          // всего 7, влезает 5: теряются 1 и 2
        var dst = new float[5];

        Assert.Equal(5, ring.Read(dst, 0, 5));
        Assert.Equal(new float[] { 3, 4, 5, 6, 7 }, dst);
    }

    [Fact]
    public void A_block_larger_than_the_ring_keeps_only_its_tail()
    {
        var ring = new FloatRing(4);
        ring.Write(Seq(1, 4), 0, 4);
        ring.Write(Seq(10, 9), 0, 9);
        var dst = new float[4];

        ring.Read(dst, 0, 4);

        Assert.Equal(new float[] { 15, 16, 17, 18 }, dst);
    }

    [Fact]
    public void DropOldest_trims_to_the_requested_size_and_clear_empties()
    {
        var ring = new FloatRing(10);
        ring.Write(Seq(1, 8), 0, 8);

        Assert.Equal(5, ring.DropOldest(3));
        Assert.Equal(3, ring.Count);
        var dst = new float[3];
        ring.Read(dst, 0, 3);
        Assert.Equal(new float[] { 6, 7, 8 }, dst);

        ring.Write(Seq(1, 2), 0, 2);
        ring.Clear();
        Assert.Equal(0, ring.Count);
        Assert.Equal(0, ring.DropOldest(5)); // нечего отбрасывать
    }

    [Fact]
    public async Task Concurrent_writer_and_reader_never_corrupt_the_stream()
    {
        var ring = new FloatRing(4096);
        const int total = 200_000;
        var received = new List<float>(total);
        var done = false;

        var writer = Task.Run(() =>
        {
            var block = new float[128];
            for (var sent = 0; sent < total; sent += block.Length)
            {
                for (var i = 0; i < block.Length; i++) block[i] = sent + i;
                while (ring.Count > ring.Capacity - block.Length) Thread.Yield(); // не переполняем: проверяем порядок
                ring.Write(block, 0, block.Length);
            }
            done = true;
        });

        var dst = new float[256];
        while (!(done && ring.Count == 0))
        {
            var n = ring.Read(dst, 0, dst.Length);
            for (var i = 0; i < n; i++) received.Add(dst[i]);
        }
        await writer;

        Assert.Equal(total - total % 128 + (total % 128 == 0 ? 0 : 128), received.Count);
        for (var i = 1; i < received.Count; i++) Assert.Equal(received[i - 1] + 1, received[i]);
    }

    [Fact]
    public void Invalid_capacity_is_rejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new FloatRing(0));
}

public class AudienceMixerTests
{
    private const int Rate = 48000;

    private static void Feed(AudienceMixer mixer, string key, float value, int samples)
    {
        var data = Enumerable.Repeat(value, samples).ToArray();
        mixer.Ring(key).Write(data, 0, data.Length);
    }

    // 100 мс стерео: больше запаса на запуск (40 мс), но меньше верхнего предела (150 мс)
    private static int Block => Rate * 2 / 10;

    [Fact]
    public void Read_overwrites_the_whole_requested_range_of_a_dirty_buffer()
    {
        // Вывод передаёт буфер, оставшийся от прошлого вызова: смеситель обязан обнулить всё запрошенное, а не часть
        var mixer = new AudienceMixer(Rate);
        var buffer = Enumerable.Repeat(0.7f, 4000).ToArray();
        mixer.Read(buffer, 100, 3000);
        Assert.All(buffer.Skip(100).Take(3000), v => Assert.Equal(0f, v));
        Assert.Equal(0.7f, buffer[99]);
        Assert.Equal(0.7f, buffer[3100]);
    }

    [Fact]
    public void Without_sources_the_output_is_silence_and_always_full()
    {
        var mixer = new AudienceMixer();
        var buf = Enumerable.Repeat(9f, 100).ToArray();

        Assert.Equal(100, mixer.Read(buf, 0, 100));
        Assert.All(buf, v => Assert.Equal(0f, v));
    }

    [Fact]
    public void Two_sources_are_summed_with_their_gains()
    {
        var mixer = new AudienceMixer();
        Feed(mixer, "a", 0.2f, Block);
        Feed(mixer, "b", 0.1f, Block);
        mixer.SetGain("a", 1f);
        mixer.SetGain("b", 3f);
        var buf = new float[1000];
        mixer.Read(buf, 0, 1000); // первый блок: коэффициенты ещё нарастают
        var steady = new float[1000];
        mixer.Read(steady, 0, 1000);

        Assert.Equal(0.2f * 1f + 0.1f * 3f, steady[500], 4);
    }

    [Fact]
    public void A_new_source_waits_for_a_small_reserve_before_playing()
    {
        var mixer = new AudienceMixer();
        Feed(mixer, "a", 0.5f, 100);        // меньше 40 мс
        mixer.SetGain("a", 1f);
        var buf = new float[100];

        mixer.Read(buf, 0, 100);

        Assert.All(buf, v => Assert.Equal(0f, v));
        Assert.Equal(100, mixer.Ring("a").Count); // накопленное не потеряно
    }

    [Fact]
    public void After_an_underrun_the_source_re_primes_instead_of_stuttering()
    {
        var mixer = new AudienceMixer();
        Feed(mixer, "a", 0.5f, Block);
        mixer.SetGain("a", 1f);
        var buf = new float[Block + 500];
        mixer.Read(buf, 0, buf.Length);       // читаем больше, чем есть: недобор
        Feed(mixer, "a", 0.5f, 100);          // подкинули чуть-чуть
        var next = new float[100];

        mixer.Read(next, 0, 100);

        Assert.All(next, v => Assert.Equal(0f, v)); // запас ещё не накоплен: пауза, а не заикание
    }

    [Fact]
    public void Gain_changes_smoothly_across_the_block()
    {
        var mixer = new AudienceMixer();
        Feed(mixer, "a", 0.8f, Block);      // ниже порога ограничителя, иначе он исказил бы проверку
        mixer.SetGain("a", 0f);
        var warm = new float[200];
        mixer.Read(warm, 0, 200);             // CurrentGain остаётся нулём
        mixer.SetGain("a", 1f);
        var buf = new float[1000];

        mixer.Read(buf, 0, 1000);

        Assert.True(buf[0] < 0.01f, "начало блока почти тихое");
        Assert.True(buf[999] > 0.79f, "к концу блока целевой уровень");
        for (var i = 2; i < 1000; i += 2) Assert.True(buf[i] >= buf[i - 2], "рост без скачков");
    }

    [Fact]
    public void The_sum_is_limited_instead_of_clipping()
    {
        var mixer = new AudienceMixer();
        Feed(mixer, "a", 0.9f, Block);
        Feed(mixer, "b", 0.9f, Block);
        mixer.SetGain("a", 1f);
        mixer.SetGain("b", 1f);
        var buf = new float[2000];
        mixer.Read(buf, 0, 2000);
        mixer.Read(buf, 0, 2000);

        Assert.All(buf, v => Assert.InRange(v, 0f, 1f));
        Assert.True(buf[1000] > 0.9f);
    }

    [Fact]
    public void A_source_that_falls_far_behind_is_trimmed_to_stay_in_sync()
    {
        var mixer = new AudienceMixer();
        Feed(mixer, "a", 0.1f, Rate * 2 / 2);    // 500 мс, больше верхнего предела в 150 мс
        mixer.SetGain("a", 1f);
        var buf = new float[100];

        mixer.Read(buf, 0, 100);

        Assert.True(mixer.Ring("a").Count < Rate * 2 * 70 / 1000, "остаток около 60 мс, а не полсекунды задержки");
    }

    [Fact]
    public void Gain_is_clamped_and_unknown_sources_are_created_on_demand()
    {
        var mixer = new AudienceMixer();

        mixer.SetGain("x", -5f);
        mixer.SetGain("y", float.MaxValue);

        Assert.Equal(new[] { "x", "y" }, mixer.SourceKeys.OrderBy(k => k));
    }

    [Fact]
    public void Removed_sources_stop_contributing()
    {
        var mixer = new AudienceMixer();
        Feed(mixer, "a", 0.5f, Block);
        mixer.SetGain("a", 1f);
        mixer.Remove("a");
        var buf = new float[100];

        mixer.Read(buf, 0, 100);

        Assert.All(buf, v => Assert.Equal(0f, v));
        Assert.Empty(mixer.SourceKeys);
    }

    [Fact]
    public void Source_peak_is_reported_after_the_gain()
    {
        var mixer = new AudienceMixer();
        Feed(mixer, "a", 0.4f, Block);
        mixer.SetGain("a", 0.5f);
        var buf = new float[2000];
        mixer.Read(buf, 0, 2000);
        mixer.Read(buf, 0, 2000);

        Assert.Equal(0.2f, mixer.PeakOf("a"), 3);
        Assert.Equal(0f, mixer.PeakOf("missing"));
    }

    private static float[] ReadBlock(AudienceMixer mixer, int samples)
    {
        var buf = new float[samples];
        mixer.Read(buf, 0, samples);
        return buf;
    }

    [Fact]
    public void Compensation_increase_does_not_amplify_audio_captured_before_the_volume_change()
    {
        // Creator mute: громкость сессии падает, усиление растёт в тысячу раз. Звук, который уже лежит в буфере
        // (и ещё ~60 мс будет приходить из Windows) записан на старой громкости и не должен получить новое усиление.
        var mixer = new AudienceMixer(Rate);
        mixer.SetLevel("a", 1f);
        mixer.SetCompensation("a", 1f);
        Feed(mixer, "a", 0.01f, Rate * 2 / 10);          // 100 мс на старой громкости
        ReadBlock(mixer, Rate * 2 / 50);                 // первый блок: уровень плавно нарастает от нуля
        mixer.SetCompensation("a", 1000f);               // громкость сессии упала
        var first = ReadBlock(mixer, Rate * 2 / 10 - Rate * 2 / 50);
        Feed(mixer, "a", 0.01f, Rate * 2 * 60 / 1000);   // ещё 60 мс старого звука, пока Windows применяет громкость
        Feed(mixer, "a", 0.00001f, Rate * 2 * 90 / 1000); // дальше звук уже тихий
        var second = ReadBlock(mixer, Rate * 2 * 150 / 1000);

        Assert.All(first, v => Assert.Equal(0.01f, v, 4));
        Assert.True(second.Max(Math.Abs) <= 0.0101f, $"всплеск: {second.Max(Math.Abs)}");
        // к концу компенсация уже действует: тихий звук снова на прежнем уровне
        Assert.Equal(0.01f, second[^2], 4);
    }

    [Fact]
    public void Compensation_decrease_does_not_boost_audio_after_the_volume_returns()
    {
        var mixer = new AudienceMixer(Rate);
        mixer.SetLevel("a", 1f);
        mixer.SetCompensation("a", 1000f);
        Feed(mixer, "a", 0.00001f, Rate * 2 / 10);       // тихий звук, усиление 1000
        ReadBlock(mixer, Rate * 2 / 50);                 // первый блок: уровень плавно нарастает от нуля
        mixer.SetCompensation("a", 1f);                  // громкость вернули
        ReadBlock(mixer, Rate * 2 / 10 - Rate * 2 / 50);
        Feed(mixer, "a", 0.00001f, Rate * 2 * 60 / 1000); // ещё 60 мс тихого звука, пока Windows применяет громкость
        Feed(mixer, "a", 0.01f, Rate * 2 * 90 / 1000);   // дальше звук на нормальной громкости
        var after = ReadBlock(mixer, Rate * 2 * 150 / 1000);

        Assert.True(after.Max(Math.Abs) <= 0.0101f, $"всплеск: {after.Max(Math.Abs)}");
        Assert.Equal(0.01f, after[^2], 4);
    }

    [Fact]
    public void First_compensation_applies_immediately()
    {
        var mixer = new AudienceMixer(Rate);
        mixer.SetLevel("a", 1f);
        mixer.SetCompensation("a", 2f);
        Feed(mixer, "a", 0.1f, Block);
        ReadBlock(mixer, 1000); // первый блок: уровень плавно нарастает от нуля
        var buf = ReadBlock(mixer, 1000);
        Assert.All(buf, v => Assert.Equal(0.2f, v, 4));
    }
}
