namespace DeckPanel.Core.Audio;

/// <summary>
/// Математика микса Audience.
///
/// Звук приложения, захваченный через process loopback, уже умножен на громкость его сессии. Измерение на Windows 10 22H2:
/// громкость сессии 100%, 50%, 20% и mute дают пик 0,500, 0,125, 0,020 и 0, то есть амплитуда равна квадрату положения ползунка.
/// Чтобы уровень Audience не зависел от уровня Creator, захваченный звук домножается на отношение целевой и фактической амплитуд.
/// В float32 это усиление не добавляет шума. Единственное, что нельзя восстановить, это полная тишина: поэтому Creator mute при
/// включённом Audience делается не флагом mute, а громкостью <see cref="CreatorSilentVolume"/>.
/// </summary>
public static class AudienceMath
{
    /// <summary>Громкость сессии, которая считается тишиной для слушателя, но сохраняет сигнал для захвата. Амплитуда 1e-6, это минус 120 дБ.</summary>
    public const float CreatorSilentVolume = 0.001f;

    /// <summary>Верхний предел компенсации. Выше ничего полезного нет: сигнал уже на уровне шума float.</summary>
    public const float MaxGain = 1_000_000f;

    /// <summary>Положение ползунка 0..1 в амплитуду. Тот же закон применяется Windows к громкости сессии.</summary>
    public static double Amplitude(double scalar)
    {
        var s = Math.Clamp(scalar, 0, 1);
        return s * s;
    }

    /// <summary>Амплитуда по уровню Audience (0..100): 0 при mute.</summary>
    public static float Level(double audienceLevel, bool audienceMuted) =>
        audienceMuted ? 0f : (float)Amplitude(audienceLevel / 100.0);

    /// <summary>
    /// Компенсация громкости сессии приложения: захваченный звук уже умножен на квадрат положения ползунка, возвращаем его.
    /// При mute сессии захват молчит, восстанавливать нечего.
    /// </summary>
    public static float Compensation(double sessionScalar, bool sessionMuted)
    {
        if (sessionMuted) return 0f;
        var actual = Amplitude(sessionScalar);
        return actual <= 0 ? 0f : (float)Math.Min(1.0 / actual, MaxGain);
    }

    /// <summary>Итоговый коэффициент усиления захваченного звука приложения.</summary>
    /// <param name="audienceLevel">Уровень Audience канала, 0..100.</param>
    /// <param name="audienceMuted">Звук канала выключен в миксе Audience.</param>
    /// <param name="sessionScalar">Фактическая громкость сессии приложения в Windows, 0..1.</param>
    /// <param name="sessionMuted">Сессия выключена флагом mute.</param>
    public static float Gain(double audienceLevel, bool audienceMuted, double sessionScalar, bool sessionMuted) =>
        Level(audienceLevel, audienceMuted) * Compensation(sessionScalar, sessionMuted);

    /// <summary>Мягкий ограничитель: ниже порога сигнал не меняется, выше плавно прижимается к единице и не клиппирует.</summary>
    public static float Limit(float x)
    {
        if (float.IsNaN(x)) return 0f; // испорченный сэмпл не должен дойти до устройства
        const float knee = 0.9f;
        var a = Math.Abs(x);
        if (a <= knee) return x;
        var over = (a - knee) / (1f - knee);
        var limited = knee + (1f - knee) * MathF.Tanh(over);
        return x < 0 ? -limited : limited;
    }
}
