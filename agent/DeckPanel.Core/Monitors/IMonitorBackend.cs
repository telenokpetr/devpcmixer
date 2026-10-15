namespace DeckPanel.Core.Monitors;

/// <summary>
/// Абстракция работы с мониторами и профилями дисплеев (DDC/CI, WMI, CCD API).
/// Позволяет тестировать MonitorsService без привязки к реальному оборудованию Windows.
/// </summary>
public interface IMonitorBackend : IDisposable
{
    /// <summary>
    /// Подключённые мониторы. DDC/CI медленный и капризный: некоторые мониторы мигают или теряют вход при частых запросах,
    /// а на телевизорах каждый запрос ждёт таймаута. Поэтому значения DDC читаются только при readDdc = true,
    /// иначе поля яркости, контраста, входов и возможностей остаются пустыми, а состав мониторов определяется дёшево.
    /// </summary>
    IReadOnlyList<DisplayMonitor> GetMonitors(bool readDdc);

    /// <summary>Устанавливает яркость монитора в процентах (0..100), пересчитывая в диапазон самого монитора.</summary>
    bool SetBrightness(string monitorId, int brightness);

    /// <summary>Устанавливает контраст монитора в процентах (0..100).</summary>
    bool SetContrast(string monitorId, int contrast);

    /// <summary>Переключает вход монитора по коду VESA VCP 0x60.</summary>
    bool SetInput(string monitorId, int inputCode);

    /// <summary>Возвращает текущую топологию дисплеев (internal, clone, extend, external).</summary>
    string? GetCurrentTopology();

    /// <summary>Переключает топологию дисплеев. Реализация сначала проверяет режим средствами Windows.</summary>
    bool SetTopology(string topology);

    /// <summary>Захватывает полную конфигурацию активных дисплеев в виде сериализованной строки.</summary>
    string? CaptureCurrentConfig();

    /// <summary>
    /// Проверяет, что Windows примет сохранённую конфигурацию, ничего не меняя. Идентификаторы видеоадаптеров внутри
    /// конфигурации могут устареть после перезагрузки или смены видеокарты, тогда проверка вернёт false.
    /// </summary>
    bool ValidateConfig(string encodedConfig);

    /// <summary>Применяет сохранённую конфигурацию дисплеев.</summary>
    bool ApplyConfig(string encodedConfig);
}
