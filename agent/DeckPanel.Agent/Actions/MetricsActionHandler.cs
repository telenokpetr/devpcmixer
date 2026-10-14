using System.Diagnostics;
using DeckPanel.Core.Actions;
using DeckPanel.Core.Metrics;

namespace DeckPanel.Agent.Actions;

/// <summary>
/// Обработчик действий для отображения метрик системы на слотах действий (кнопках пульта).
/// Выводит текущие значения датчиков (CPU, GPU, RAM, диск, сеть) с цветовой индикацией нагрузки.
/// Нажатие на кнопку по умолчанию открывает диспетчер задач Windows (taskmgr.exe).
/// </summary>
public sealed class MetricsActionHandler : IActionHandler
{
    private static readonly string[] SensorOptions = new[]
    {
        MetricCatalog.CpuLoad,
        MetricCatalog.CpuTemp,
        MetricCatalog.CpuPower,
        MetricCatalog.CpuClock,
        MetricCatalog.GpuLoad,
        MetricCatalog.GpuTemp,
        MetricCatalog.GpuPower,
        MetricCatalog.GpuClock,
        MetricCatalog.GpuMemLoad,
        MetricCatalog.RamLoad,
        MetricCatalog.RamUsed,
        MetricCatalog.DiskActivity,
        MetricCatalog.DiskRead,
        MetricCatalog.DiskWrite,
        MetricCatalog.NetDown,
        MetricCatalog.NetUp,
    };

    public IReadOnlyList<ActionDescriptor> Descriptors { get; } = new[]
    {
        new ActionDescriptor(
            "metric.cpu_load",
            "Загрузка CPU (%)",
            ActionCategories.Metrics,
            "⚡",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "metric.cpu_temp",
            "Температура CPU (°C)",
            ActionCategories.Metrics,
            "🌡️",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "metric.gpu_load",
            "Загрузка GPU (%)",
            ActionCategories.Metrics,
            "🎮",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "metric.gpu_temp",
            "Температура GPU (°C)",
            ActionCategories.Metrics,
            "🔥",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "metric.ram_load",
            "Загрузка RAM (%)",
            ActionCategories.Metrics,
            "🧠",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "metric.ram_free",
            "Свободная память RAM",
            ActionCategories.Metrics,
            "💾",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "metric.ram_used",
            "Занятая память RAM",
            ActionCategories.Metrics,
            "💾",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "metric.disk_activity",
            "Активность диска (%)",
            ActionCategories.Metrics,
            "💿",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "metric.net_down",
            "Сеть: Загрузка (D)",
            ActionCategories.Metrics,
            "📥",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "metric.net_up",
            "Сеть: Отдача (U)",
            ActionCategories.Metrics,
            "📤",
            Array.Empty<ActionParamDef>()),

        new ActionDescriptor(
            "metric.sensor",
            "Датчик системы",
            ActionCategories.Metrics,
            "📊",
            new[]
            {
                new ActionParamDef("sensor", "Датчик", "select", SensorOptions, MetricCatalog.CpuLoad)
            }),
    };

    public Task<ActionResult> ExecuteAsync(string actionType, IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default)
    {
        try
        {
            if (actionType.StartsWith("metric."))
            {
                // Запуск диспетчера задач Windows
                Process.Start(new ProcessStartInfo
                {
                    FileName = "taskmgr.exe",
                    UseShellExecute = true,
                });
                return Task.FromResult(new ActionResult(true));
            }

            return Task.FromResult(new ActionResult(false, $"Неизвестное действие: {actionType}"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new ActionResult(false, ex.Message));
        }
    }

    public void Dispose() { }
}
