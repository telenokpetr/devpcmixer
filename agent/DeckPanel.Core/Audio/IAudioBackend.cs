namespace DeckPanel.Core.Audio;

/// <summary>Одна аудиосессия Windows (одно приложение может иметь несколько, например браузер).</summary>
public sealed record AudioSession(
    string Id,
    int ProcessId,
    string Process,
    string Name,
    bool IsSystem,
    bool Active,
    float Volume,
    bool Muted,
    string? DeviceId = null);

/// <summary>Состояние микрофона по умолчанию.</summary>
public sealed record MicState(float Volume, bool Muted);

/// <summary>Мастер-громкость основного выхода Windows, без перечисления сессий.</summary>
public sealed record OutputVolumeState(string DeviceId, float Volume, bool Muted, bool VolumeAvailable = true, string VolumeSource = "windows");

/// <summary>
/// Доступ к звуковой подсистеме. Все вызовы идут из одного потока микшера, поэтому реализации
/// не обязаны быть потокобезопасными, но обязаны жить в том же COM-апартаменте, где созданы.
/// </summary>
public interface IAudioBackend : IDisposable
{
    /// <summary>Имя устройства вывода по умолчанию или null, если звука нет.</summary>
    string? DeviceName { get; }

    /// <summary>Перечитать сессии устройства вывода по умолчанию. Дорогая операция, вызывается раз в секунду.</summary>
    IReadOnlyList<AudioSession> GetSessions();

    void SetSession(string sessionId, float? volume, bool? muted);

    /// <summary>Пиковый уровень сессии, 0..1 (линейная амплитуда). Дешёвый вызов, годится для 25 Гц.</summary>
    float GetPeak(string sessionId);

    /// <summary>Пик основного устройства вывода; null, если измерение недоступно.</summary>
    float? GetOutputPeak() => null;

    /// <summary>Быстрое чтение громкости основного выхода, включая кнопки Bluetooth-устройства.</summary>
    OutputVolumeState? GetOutputVolume(string? deviceId = null) => null;

    /// <summary>Микрофон по умолчанию или null, если его нет.</summary>
    MicState? GetMic();

    void SetMic(float? volume, bool? muted);

    float GetMicPeak();

    /// <summary>Перечисление устройств вывода звука.</summary>
    IReadOnlyList<AudioDeviceDef> GetDevices();

    /// <summary>Смена устройства воспроизведения по умолчанию в Windows.</summary>
    bool SetDefaultDevice(string deviceId);

    /// <summary>
    /// Назначает процессам приложения устройство вывода; null возвращает устройство по умолчанию.
    /// Реализация по умолчанию ничего не умеет: не все сборки Windows это позволяют.
    /// </summary>
    bool SetAppOutput(IReadOnlyList<int> processIds, string? deviceId) => false;

    /// <summary>Можно ли назначать приложениям устройства вывода на этом компьютере.</summary>
    bool CanRouteApps => false;

    /// <summary>Управление мастер-громкостью и mute конкретного устройства.</summary>
    void SetDeviceVolume(string deviceId, float? volume, bool? muted);
}
