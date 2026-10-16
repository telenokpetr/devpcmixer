namespace DeckPanel.Core.Mic;

public sealed class DenoiseConfig { public bool Enabled { get; set; } public double Strength { get; set; } = 0.5; }

public sealed class GateConfig
{
    public bool Enabled { get; set; }
    public double ThresholdDb { get; set; } = -50;
    public double AttackMs { get; set; } = 5;
    public double HoldMs { get; set; } = 100;
    public double ReleaseMs { get; set; } = 200;
    public double RangeDb { get; set; } = -60;
}

public sealed class EqConfig
{
    public bool Enabled { get; set; }
    /// <summary>Низкие (полка 120 Гц), дБ.</summary>
    public double LowDb { get; set; }
    public double MidDb { get; set; }
    public double MidHz { get; set; } = 1500;
    public double MidQ { get; set; } = 1;
    /// <summary>Высокие (полка 8 кГц), дБ.</summary>
    public double HighDb { get; set; }
}

public sealed class CompressorConfig
{
    public bool Enabled { get; set; }
    public double ThresholdDb { get; set; } = -18;
    public double Ratio { get; set; } = 3;
    public double AttackMs { get; set; } = 10;
    public double ReleaseMs { get; set; } = 120;
    public double KneeDb { get; set; } = 6;
    public double MakeupDb { get; set; }
}

public sealed class LimiterConfig { public bool Enabled { get; set; } = true; public double CeilingDb { get; set; } = -1; }

/// <summary>Обработка микрофона: цепочка фильтров, результат уходит на выбранное устройство (обычно виртуальный кабель).</summary>
public sealed class MicConfig
{
    public bool Enabled { get; set; }

    /// <summary>Устройство вывода, куда уходит обработанный звук. Приложения выбирают в качестве микрофона другой конец этого кабеля.</summary>
    public string? OutputDeviceId { get; set; }

    /// <summary>Микрофон; null это микрофон по умолчанию.</summary>
    public string? InputDeviceId { get; set; }

    public double InputGainDb { get; set; }
    public double OutputGainDb { get; set; }
    public bool HighPass { get; set; } = true;
    public double HighPassHz { get; set; } = 80;
    public DenoiseConfig Denoise { get; set; } = new();
    public GateConfig Gate { get; set; } = new();
    public EqConfig Eq { get; set; } = new();
    public CompressorConfig Compressor { get; set; } = new();
    public LimiterConfig Limiter { get; set; } = new();
    /// <summary>Добавлять обработанный голос в микс Audience (для зрителей на стриме).</summary>
    public bool ToAudience { get; set; }
    public double AudienceLevel { get; set; } = 1.0;
    public string Preset { get; set; } = "";

    // NaN и бесконечность допускаем при копировании: настройки приходят из сети, и очищает их потом Clamp
    private static readonly System.Text.Json.JsonSerializerOptions CopyOptions = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public MicConfig Clone() => System.Text.Json.JsonSerializer.Deserialize<MicConfig>(System.Text.Json.JsonSerializer.Serialize(this, CopyOptions), CopyOptions)!;

    /// <summary>Приводит значения к допустимым диапазонам: настройки приходят из сети и из файла.</summary>
    public void Clamp()
    {
        InputGainDb = Math.Clamp(Safe(InputGainDb), -24, 24);
        OutputGainDb = Math.Clamp(Safe(OutputGainDb), -24, 24);
        HighPassHz = Math.Clamp(Safe(HighPassHz, 80), 20, 300);
        Denoise.Strength = Math.Clamp(Safe(Denoise.Strength, 0.5), 0, 1);
        Gate.ThresholdDb = Math.Clamp(Safe(Gate.ThresholdDb, -50), -80, -10);
        Gate.AttackMs = Math.Clamp(Safe(Gate.AttackMs, 5), 1, 100);
        Gate.HoldMs = Math.Clamp(Safe(Gate.HoldMs, 100), 0, 1000);
        Gate.ReleaseMs = Math.Clamp(Safe(Gate.ReleaseMs, 200), 10, 2000);
        Gate.RangeDb = Math.Clamp(Safe(Gate.RangeDb, -60), -90, -6);
        Eq.LowDb = Math.Clamp(Safe(Eq.LowDb), -15, 15);
        Eq.MidDb = Math.Clamp(Safe(Eq.MidDb), -15, 15);
        Eq.HighDb = Math.Clamp(Safe(Eq.HighDb), -15, 15);
        Eq.MidHz = Math.Clamp(Safe(Eq.MidHz, 1500), 200, 6000);
        Eq.MidQ = Math.Clamp(Safe(Eq.MidQ, 1), 0.3, 6);
        Compressor.ThresholdDb = Math.Clamp(Safe(Compressor.ThresholdDb, -18), -60, 0);
        Compressor.Ratio = Math.Clamp(Safe(Compressor.Ratio, 3), 1, 20);
        Compressor.AttackMs = Math.Clamp(Safe(Compressor.AttackMs, 10), 1, 200);
        Compressor.ReleaseMs = Math.Clamp(Safe(Compressor.ReleaseMs, 120), 10, 2000);
        Compressor.KneeDb = Math.Clamp(Safe(Compressor.KneeDb, 6), 0, 24);
        Compressor.MakeupDb = Math.Clamp(Safe(Compressor.MakeupDb), 0, 24);
        Limiter.CeilingDb = Math.Clamp(Safe(Limiter.CeilingDb, -1), -12, 0);
        AudienceLevel = Math.Clamp(Safe(AudienceLevel, 1), 0, 1.5);
    }

    private static double Safe(double v, double fallback = 0) => double.IsFinite(v) ? v : fallback;
}

/// <summary>Готовые наборы настроек.</summary>
public static class MicPresets
{
    public static readonly string[] Names = { "clean", "stream", "call", "podcast" };

    public static string Title(string name) => name switch
    {
        "stream" => "Стрим",
        "call" => "Звонок",
        "podcast" => "Подкаст",
        _ => "Без обработки",
    };

    /// <summary>Применяет набор, сохраняя устройства, включённость и усиление.</summary>
    public static MicConfig Apply(MicConfig current, string name)
    {
        var c = new MicConfig
        {
            Enabled = current.Enabled, OutputDeviceId = current.OutputDeviceId, InputDeviceId = current.InputDeviceId,
            InputGainDb = current.InputGainDb, OutputGainDb = current.OutputGainDb, Preset = name,
        };
        switch (name)
        {
            case "stream": // голос для трансляции: фоновый шум и дыхание убраны, ровная громкость, лёгкая яркость
                c.Denoise = new DenoiseConfig { Enabled = true, Strength = 0.5 };
                c.Gate = new GateConfig { Enabled = true, ThresholdDb = -48, HoldMs = 120 };
                c.Eq = new EqConfig { Enabled = true, LowDb = -2, MidDb = 1.5, MidHz = 2500, HighDb = 2.5 };
                c.Compressor = new CompressorConfig { Enabled = true, ThresholdDb = -20, Ratio = 3.5, MakeupDb = 4 };
                break;
            case "call": // разборчивая речь в Discord и звонках: сильное шумоподавление
                c.Denoise = new DenoiseConfig { Enabled = true, Strength = 0.75 };
                c.Gate = new GateConfig { Enabled = true, ThresholdDb = -45, HoldMs = 150 };
                c.Eq = new EqConfig { Enabled = true, LowDb = -4, MidDb = 2, MidHz = 2000, HighDb = 1 };
                c.Compressor = new CompressorConfig { Enabled = true, ThresholdDb = -22, Ratio = 4, MakeupDb = 5 };
                break;
            case "podcast": // тёплый плотный голос
                c.Denoise = new DenoiseConfig { Enabled = true, Strength = 0.35 };
                c.Eq = new EqConfig { Enabled = true, LowDb = 2.5, MidDb = 1, MidHz = 3000, HighDb = 1.5 };
                c.Compressor = new CompressorConfig { Enabled = true, ThresholdDb = -24, Ratio = 3, MakeupDb = 4, ReleaseMs = 200 };
                break;
        }
        return c;
    }
}

/// <summary>Уровни сигнала для индикаторов, дБ.</summary>
public sealed record MicMeters(double InputDb, double OutputDb, double ReductionDb, bool GateOpen)
{
    public static readonly MicMeters Silent = new(-90, -90, 0, true);
}

public sealed record MicStatus(bool Enabled, bool Running, string Message)
{
    public static readonly MicStatus Off = new(false, false, "Обработка микрофона выключена");
}

/// <summary>Микрофон, доступный для выбора: идентификатор устройства Windows и название.</summary>
public sealed record MicInput(string Id, string Name, bool IsDefault);

public sealed record MicState(MicConfig Config, MicStatus Status, MicMeters Meters, IReadOnlyList<MicInput>? Inputs = null);

/// <summary>Движок обработки: захватывает микрофон, прогоняет через цепочку и играет на выбранное устройство.</summary>
public interface IMicEngine : IDisposable
{
    /// <summary>Применяет настройки и возвращает состояние. Включение и выключение, смена устройств выполняются в фоне.</summary>
    MicStatus Configure(MicConfig config);

    MicMeters Meters { get; }

    event Action<MicStatus>? StatusChanged;
}
