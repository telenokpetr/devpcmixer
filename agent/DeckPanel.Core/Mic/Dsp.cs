namespace DeckPanel.Core.Mic;

/// <summary>Базовые блоки обработки звука. Работают с одним каналом (mono), частота дискретизации 48 кГц. Не зависят от Windows.</summary>
public static class DspMath
{
    public static float DbToLinear(double db) => (float)Math.Pow(10.0, db / 20.0);

    public static double LinearToDb(double linear) => 20.0 * Math.Log10(Math.Max(linear, 1e-9));

    /// <summary>Коэффициент одного полюса: за timeMs сигнал проходит около 63% пути.</summary>
    public static float TimeCoefficient(double timeMs, int sampleRate) =>
        timeMs <= 0 ? 0f : (float)Math.Exp(-1.0 / (timeMs * 0.001 * sampleRate));
}

public enum BiquadType { HighPass, LowShelf, HighShelf, Peak }

/// <summary>Двухполюсный фильтр по формулам RBJ (Audio EQ Cookbook).</summary>
public sealed class Biquad
{
    private float _b0 = 1, _b1, _b2, _a1, _a2;
    private float _x1, _x2, _y1, _y2;

    public Biquad(BiquadType type, double frequencyHz, double gainDb, double q, int sampleRate) => Set(type, frequencyHz, gainDb, q, sampleRate);

    public void Set(BiquadType type, double frequencyHz, double gainDb, double q, int sampleRate)
    {
        var f = Math.Clamp(frequencyHz, 10, sampleRate * 0.45);
        var w0 = 2 * Math.PI * f / sampleRate;
        var cos = Math.Cos(w0);
        var sin = Math.Sin(w0);
        q = Math.Max(q, 0.1);
        var alpha = sin / (2 * q);
        var a = Math.Pow(10, gainDb / 40.0);
        double b0, b1, b2, a0, a1, a2;

        switch (type)
        {
            case BiquadType.HighPass:
                b0 = (1 + cos) / 2; b1 = -(1 + cos); b2 = (1 + cos) / 2;
                a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                break;
            case BiquadType.LowShelf:
            {
                var s = 2 * Math.Sqrt(a) * alpha;
                b0 = a * ((a + 1) - (a - 1) * cos + s); b1 = 2 * a * ((a - 1) - (a + 1) * cos); b2 = a * ((a + 1) - (a - 1) * cos - s);
                a0 = (a + 1) + (a - 1) * cos + s; a1 = -2 * ((a - 1) + (a + 1) * cos); a2 = (a + 1) + (a - 1) * cos - s;
                break;
            }
            case BiquadType.HighShelf:
            {
                var s = 2 * Math.Sqrt(a) * alpha;
                b0 = a * ((a + 1) + (a - 1) * cos + s); b1 = -2 * a * ((a - 1) + (a + 1) * cos); b2 = a * ((a + 1) + (a - 1) * cos - s);
                a0 = (a + 1) - (a - 1) * cos + s; a1 = 2 * ((a - 1) - (a + 1) * cos); a2 = (a + 1) - (a - 1) * cos - s;
                break;
            }
            default: // Peak
                b0 = 1 + alpha * a; b1 = -2 * cos; b2 = 1 - alpha * a;
                a0 = 1 + alpha / a; a1 = -2 * cos; a2 = 1 - alpha / a;
                break;
        }
        _b0 = (float)(b0 / a0); _b1 = (float)(b1 / a0); _b2 = (float)(b2 / a0);
        _a1 = (float)(a1 / a0); _a2 = (float)(a2 / a0);
    }

    public float Process(float x)
    {
        var y = _b0 * x + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
        _x2 = _x1; _x1 = x; _y2 = _y1; _y1 = y;
        return y;
    }

    public void Reset() { _x1 = _x2 = _y1 = _y2 = 0; }
}

/// <summary>Шумовой гейт: закрывается, когда уровень ниже порога, и плавно приглушает звук на заданную глубину.</summary>
public sealed class NoiseGate
{
    private readonly int _rate;
    private float _level;          // сглаженная огибающая, линейная
    private float _gain = 1f;
    private int _holdLeft;

    public double ThresholdDb { get; set; } = -50;
    public double AttackMs { get; set; } = 5;
    public double HoldMs { get; set; } = 100;
    public double ReleaseMs { get; set; } = 200;
    public double RangeDb { get; set; } = -60;
    public bool IsOpen { get; private set; } = true;

    public NoiseGate(int sampleRate) => _rate = sampleRate;

    public float Process(float x)
    {
        var detect = Math.Abs(x);
        // огибающая: быстрый подъём, медленный спад, чтобы не «дребезжать» на периоде сигнала
        var coef = detect > _level ? DspMath.TimeCoefficient(1, _rate) : DspMath.TimeCoefficient(30, _rate);
        _level = coef * _level + (1 - coef) * detect;

        var above = DspMath.LinearToDb(_level) >= ThresholdDb;
        if (above) { _holdLeft = (int)(HoldMs * 0.001 * _rate); IsOpen = true; }
        else if (_holdLeft > 0) _holdLeft--;
        else IsOpen = false;

        var target = IsOpen ? 1f : DspMath.DbToLinear(RangeDb);
        var smooth = target > _gain ? DspMath.TimeCoefficient(AttackMs, _rate) : DspMath.TimeCoefficient(ReleaseMs, _rate);
        _gain = smooth * _gain + (1 - smooth) * target;
        return x * _gain;
    }
}

/// <summary>Компрессор с мягким коленом: уменьшает разницу между тихими и громкими фразами.</summary>
public sealed class Compressor
{
    private readonly int _rate;
    private double _reductionDb; // текущее сжатие в дБ, положительное число

    public double ThresholdDb { get; set; } = -18;
    public double Ratio { get; set; } = 3;
    public double AttackMs { get; set; } = 10;
    public double ReleaseMs { get; set; } = 120;
    public double KneeDb { get; set; } = 6;
    public double MakeupDb { get; set; }

    /// <summary>Сжатие в дБ на последнем отсчёте: для индикатора.</summary>
    public double GainReductionDb => _reductionDb;

    public Compressor(int sampleRate) => _rate = sampleRate;

    public float Process(float x)
    {
        var levelDb = DspMath.LinearToDb(Math.Abs(x));
        var over = levelDb - ThresholdDb;
        double target;
        if (2 * over < -KneeDb) target = 0;
        else if (2 * Math.Abs(over) <= KneeDb)
        {
            var t = over + KneeDb / 2;
            target = (1 - 1 / Math.Max(Ratio, 1)) * t * t / (2 * Math.Max(KneeDb, 1e-6));
        }
        else target = (1 - 1 / Math.Max(Ratio, 1)) * over;

        // быстро нарастает при громком, медленно отпускает
        var coef = target > _reductionDb ? DspMath.TimeCoefficient(AttackMs, _rate) : DspMath.TimeCoefficient(ReleaseMs, _rate);
        _reductionDb = coef * _reductionDb + (1 - coef) * target;
        return x * DspMath.DbToLinear(MakeupDb - _reductionDb);
    }
}

/// <summary>Ограничитель: ничто не выходит выше потолка, чтобы не было хрипа на крике.</summary>
public sealed class Limiter
{
    private readonly int _rate;
    private float _gain = 1f;

    public double CeilingDb { get; set; } = -1;
    public double ReleaseMs { get; set; } = 80;

    public Limiter(int sampleRate) => _rate = sampleRate;

    public float Process(float x)
    {
        var ceiling = DspMath.DbToLinear(CeilingDb);
        var need = Math.Abs(x) > ceiling ? ceiling / Math.Abs(x) : 1f;
        // мгновенная атака, плавный возврат
        _gain = need < _gain ? need : DspMath.TimeCoefficient(ReleaseMs, _rate) * _gain + (1 - DspMath.TimeCoefficient(ReleaseMs, _rate)) * need;
        var y = x * _gain;
        return Math.Clamp(y, -ceiling, ceiling); // страховка от выбросов между отсчётами
    }
}

/// <summary>
/// Шумоподавление по спектру: оценивает шум в паузах речи и вычитает его из спектра. Окна по 512 отсчётов с перекрытием 50%,
/// задержка около 11 мс. Сила 0..1: больше сила, глубже подавление и выше риск «водянистого» звука.
/// </summary>
public sealed class Denoiser
{
    private const int N = 512, Hop = N / 2, Bins = N / 2 + 1;
    private readonly float[] _window = new float[N];
    private readonly float[] _input = new float[N];
    private readonly float[] _overlap = new float[N];
    private readonly double[] _re = new double[N], _im = new double[N];
    private readonly double[] _noise = new double[Bins];
    private readonly double[] _gains = new double[Bins];
    private readonly float[] _outQueue = new float[Hop];
    private int _filled;       // сколько новых отсчётов накоплено для следующего кадра
    private int _outPos = Hop; // позиция выдачи из готового блока
    private double _minEnergy = double.MaxValue;
    private bool _noiseReady;

    public double Strength { get; set; } = 0.5;

    public Denoiser()
    {
        for (var i = 0; i < N; i++) _window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N)); // Hann: при шаге N/2 даёт в сумме единицу
        Array.Fill(_gains, 1.0);
    }

    public float Process(float x)
    {
        // выдача: сначала отдаём результат предыдущего кадра (задержка Hop отсчётов)
        float y = _outPos < Hop ? _outQueue[_outPos++] : 0f;

        _input[N - Hop + _filled] = x;
        if (++_filled == Hop)
        {
            ProcessFrame();
            Array.Copy(_input, Hop, _input, 0, N - Hop); // сдвиг: вторая половина становится первой
            _filled = 0;
        }
        return y;
    }

    private void ProcessFrame()
    {
        double energy = 0;
        for (var i = 0; i < N; i++)
        {
            _re[i] = _input[i] * _window[i];
            _im[i] = 0;
            energy += _re[i] * _re[i];
        }
        Fft(_re, _im, false);

        // Оценка шума: минимум энергии медленно растёт, чтобы следить за изменением фона; в тихих кадрах обновляем спектр шума
        _minEnergy = Math.Min(energy, _minEnergy * 1.0004 + 1e-12);
        var quiet = energy < _minEnergy * 2.5 + 1e-9;
        for (var k = 0; k < Bins; k++)
        {
            var mag = Math.Sqrt(_re[k] * _re[k] + _im[k] * _im[k]);
            if (!_noiseReady) _noise[k] = mag;
            else if (quiet) _noise[k] = 0.9 * _noise[k] + 0.1 * mag;
            else if (mag < _noise[k]) _noise[k] = mag;
        }
        _noiseReady = true;

        var alpha = 1.0 + 2.5 * Strength;                       // насколько агрессивно вычитаем
        var floor = Math.Pow(10, -(6 + 20 * Strength) / 20.0);  // глубина подавления
        for (var k = 0; k < Bins; k++)
        {
            var mag = Math.Sqrt(_re[k] * _re[k] + _im[k] * _im[k]);
            var g = mag > 1e-12 ? Math.Max(floor, 1 - alpha * _noise[k] / mag) : floor;
            _gains[k] = 0.6 * _gains[k] + 0.4 * g;              // сглаживание во времени против «музыкального шума»
            _re[k] *= _gains[k]; _im[k] *= _gains[k];
            if (k > 0 && k < N / 2) { _re[N - k] = _re[k]; _im[N - k] = -_im[k]; }
        }
        Fft(_re, _im, true);

        // наложение с хвостом прошлого кадра
        for (var i = 0; i < N; i++) _overlap[i] += (float)_re[i];
        Array.Copy(_overlap, 0, _outQueue, 0, Hop);
        Array.Copy(_overlap, Hop, _overlap, 0, N - Hop);
        Array.Clear(_overlap, N - Hop, Hop);
        _outPos = 0;
    }

    /// <summary>Быстрое преобразование Фурье по основанию 2 на месте.</summary>
    private static void Fft(double[] re, double[] im, bool inverse)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var len = 2; len <= n; len <<= 1)
        {
            var ang = 2 * Math.PI / len * (inverse ? 1 : -1);
            var wr = Math.Cos(ang);
            var wi = Math.Sin(ang);
            for (var i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (var k = 0; k < len / 2; k++)
                {
                    var ur = re[i + k]; var ui = im[i + k];
                    var vr = re[i + k + len / 2] * cr - im[i + k + len / 2] * ci;
                    var vi = re[i + k + len / 2] * ci + im[i + k + len / 2] * cr;
                    re[i + k] = ur + vr; im[i + k] = ui + vi;
                    re[i + k + len / 2] = ur - vr; im[i + k + len / 2] = ui - vi;
                    var nr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = nr;
                }
            }
        }
        if (inverse) for (var i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
    }
}
