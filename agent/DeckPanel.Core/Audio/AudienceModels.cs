namespace DeckPanel.Core.Audio;

/// <summary>Один источник в миксе Audience: приложение, уровень Audience и компенсация громкости его сессии.</summary>
/// <param name="Key">Стабильный ключ приложения (имя процесса без .exe в нижнем регистре).</param>
/// <param name="ProcessId">Любой живой процесс приложения. Движок сам находит корень дерева процессов.</param>
/// <param name="Level">Амплитуда по уровню Audience, 0..1 (0 при mute). Применяется сразу.</param>
/// <param name="Compensation">Обратная величина амплитуды сессии в Windows. Применяется с задержкой, совпадающей с задержкой самого звука,
/// см. <see cref="AudienceMixer.SetCompensation"/>.</param>
public sealed record AudienceSource(string Key, string Process, int ProcessId, string Channel, float Level, float Compensation)
{
    /// <summary>Итоговое усиление захваченного звука.</summary>
    public float Gain => Level * Compensation;
}

/// <summary>Что должен играть выход Audience: устройство и набор источников. DeviceId = null означает «выключено».</summary>
public sealed record AudienceFeed(string? DeviceId, IReadOnlyList<AudienceSource> Sources)
{
    public static readonly AudienceFeed Off = new(null, Array.Empty<AudienceSource>());

    /// <summary>Ключ для сравнения: структурное равенство списков в record не работает.</summary>
    public string Key => $"{DeviceId}|" + string.Join(';', Sources.Select(s => $"{s.Key}:{s.ProcessId}:{s.Level:R}:{s.Compensation:R}"));
}

/// <summary>Состояние выхода Audience для панели.</summary>
/// <param name="Enabled">Устройство выбрано.</param>
/// <param name="Active">Выход реально играет.</param>
/// <param name="Message">Понятное пояснение: что происходит или что не так.</param>
/// <param name="Sources">Сколько приложений захвачено.</param>
public sealed record AudienceStatus(bool Enabled, bool Active, string Message, int Sources)
{
    public static readonly AudienceStatus Off = new(false, false, "Выход Audience выключен", 0);
}

/// <summary>
/// Выход Audience: захватывает звук приложений и играет их смесь на выбранное устройство.
/// Update вызывается часто (при каждом движении фейдера) и не должен блокироваться: тяжёлое выполняется в фоне.
/// </summary>
public interface IAudienceEngine : IDisposable
{
    /// <summary>Применяет новый набор источников и возвращает текущее состояние.</summary>
    AudienceStatus Update(AudienceFeed feed);

    /// <summary>Состояние изменилось асинхронно (запуск завершился, устройство пропало).</summary>
    event Action<AudienceStatus>? StatusChanged;
}
