using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace DeckPanel.Agent;

/// <summary>Права администратора: проверка и перезапуск агента с запросом UAC.</summary>
internal static class Elevation
{
    private const int ErrorCancelled = 1223; // пользователь нажал «Нет» в окне UAC

    public static bool IsAdministrator()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    /// <summary>
    /// Запускает новый экземпляр агента от администратора. Новый экземпляр ждёт завершения текущего процесса
    /// (аргумент --wait-pid), чтобы не бороться за порт. Возвращает false, если запуск не удался или UAC отклонён.
    /// </summary>
    public static bool TryRestartElevated(IEnumerable<string> originalArgs, bool waitForThisProcess)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;

        var args = originalArgs
            .Where(a => a is not "--elevate")
            .ToList();
        // старый --wait-pid и его значение убираем, чтобы не копились при повторных перезапусках
        for (var i = args.Count - 1; i >= 0; i--)
        {
            if (args[i] != "--wait-pid") continue;
            args.RemoveAt(i);
            if (i < args.Count) args.RemoveAt(i);
        }
        if (waitForThisProcess) args.AddRange(new[] { "--wait-pid", Environment.ProcessId.ToString() });

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        try
        {
            Process.Start(psi);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return false;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Ждёт завершения процесса, но не дольше таймаута. Нужен после перезапуска от администратора.</summary>
    public static void WaitForExit(int pid, TimeSpan timeout)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.WaitForExit(timeout);
        }
        catch (ArgumentException) { /* процесса уже нет */ }
        catch (InvalidOperationException) { }
    }
}
