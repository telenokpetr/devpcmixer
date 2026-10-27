using DeckPanel.Core.Alerts;
using DeckPanel.Core.Schedule;
using DeckPanel.Core.Voice;

namespace DeckPanel.Agent.Server;

/// <summary>Каждые несколько секунд проверяет планировщик: будильники звонят на планшетах, напоминания показываются предупреждением, команды выполняются.</summary>
public sealed class ScheduleHost(ScheduleService schedule, AlertService alerts, VoiceExecutor voice, ILogger<ScheduleHost> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                foreach (var task in schedule.TakeDue(DateTime.Now, DateTimeOffset.UtcNow)) await RunAsync(task, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { log.LogWarning(ex, "Планировщик: сбой проверки задач"); }
            try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task RunAsync(ScheduleTask task, CancellationToken ct)
    {
        log.LogInformation("Планировщик: сработала задача «{Title}» ({Kind})", task.Title, task.Kind);
        switch (task.Kind)
        {
            case TaskKinds.Alarm:
                schedule.StartAlarm(task);
                alerts.Raise(AlertLevels.Critical, "Будильник", task.Title);
                break;
            case TaskKinds.Reminder:
                alerts.Raise(AlertLevels.Warning, "Напоминание", task.Title);
                break;
            case TaskKinds.Command:
                var result = await voice.ExecuteAsync(task.Command, ct);
                alerts.Raise(result.Success ? AlertLevels.Info : AlertLevels.Warning, task.Title, result.Reply);
                break;
        }
    }
}
