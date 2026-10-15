namespace DeckPanel.Core.Monitors;

/// <summary>
/// Инструменты экрана, не связанные с DDC/CI: курсор, замок мыши, основной монитор и затемнение.
/// Реализация для Windows рисует затемнение окнами поверх экрана, поэтому работает на любом мониторе, в том числе на ТВ без DDC/CI.
/// </summary>
public interface IScreenBackend : IDisposable
{
    /// <summary>Переносит курсор в точку рабочего стола.</summary>
    bool MoveCursor(int x, int y);

    /// <summary>Запирает курсор внутри прямоугольника. null снимает замок.</summary>
    bool ClipCursor(ScreenRect? area);

    /// <summary>Текущий замок курсора или null, если курсор свободен.</summary>
    ScreenRect? GetClip();

    /// <summary>Делает монитор основным (меню «Пуск», панель задач), остальные сдвигаются так, чтобы раскладка не изменилась.</summary>
    bool SetPrimary(string device);

    /// <summary>Затемняет монитор чёрным слоем: 0 убирает слой, 100 даёт полностью чёрный экран. Слой не мешает мыши и клавиатуре.</summary>
    void SetDim(string device, ScreenRect area, int percent);

    /// <summary>Убирает все слои затемнения.</summary>
    void ClearDim();

    /// <summary>
    /// Переносит на монитор окна приложения (по имени процесса без .exe), которых нет в moved, и запоминает их там.
    /// Окна, которые пользователь перенёс сам после этого, не трогаются. Возвращает число перенесённых окон.
    /// </summary>
    int MoveAppWindows(string processName, ScreenRect area, ISet<long> moved) => 0;
}
