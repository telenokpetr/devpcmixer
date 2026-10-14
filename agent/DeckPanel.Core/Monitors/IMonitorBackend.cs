namespace DeckPanel.Core.Monitors;

/// <summary>
/// Абстракция работы с мониторами и профилями дисплеев (DDC/CI, WMI, CCD API).
/// Позволяет тестировать MonitorsService без привязки к реальному оборудованию Windows.
/// </summary>
public interface IMonitorBackend : IDisposable
{
    /// <summary>Опрашивает подключённые мониторы и их текущие параметры.</summary>
    IReadOnlyList<DisplayMonitor> GetMonitors();

    /// <summary>Устанавливает яркость монитора (0..100).</summary>
    bool SetBrightness(string monitorId, int brightness);

    /// <summary>Устанавливает контраст монитора (0..100).</summary>
    bool SetContrast(string monitorId, int contrast);

    /// <summary>Переключает вход монитора по коду VESA VCP 0x60.</summary>
    bool SetInput(string monitorId, int inputCode);

    /// <summary>Возвращает текущую топологию дисплеев (internal, clone, extend, external).</summary>
    string? GetCurrentTopology();

    /// <summary>Переключает топологию дисплеев (internal, clone, extend, external).</summary>
    bool SetTopology(string topology);

    /// <summary>Захватывает полную конфигурацию активных дисплеев в виде сериализованной строки.</summary>
    string? CaptureCurrentConfig();

    /// <summary>Применяет сохранённую конфигурацию дисплеев.</summary>
    bool ApplyConfig(string encodedConfig);
}
