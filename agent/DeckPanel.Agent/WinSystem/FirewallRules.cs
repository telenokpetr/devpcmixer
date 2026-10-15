using System.ComponentModel;
using System.Diagnostics;
using DeckPanel.Core.Security;

namespace DeckPanel.Agent.WinSystem;

/// <summary>Правила брандмауэра Windows для доступа с телефона и планшета. Создание требует прав администратора и запрашивает UAC.</summary>
internal static class FirewallRules
{
    /// <summary>true, если правило для порта агента уже есть. Не требует прав администратора.</summary>
    public static bool IsOpen(int port)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("netsh", FirewallCommands.ShowTcpArguments())
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (p is null) return false;
            var output = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(5000))
            {
                try { p.Kill(); } catch (InvalidOperationException) { }
                return false;
            }
            // Правило могло остаться от другого порта: проверяем, что в нём наш
            return p.ExitCode == 0 && output.Contains(port.ToString(), StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Создаёт правила через запрос UAC. Возвращает null при успехе, иначе понятное пояснение.</summary>
    public static string? TryOpen(int port, int discoveryPort)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + FirewallCommands.AddCommandLine(port, discoveryPort))
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (p is null) return "Не удалось запустить настройку брандмауэра";
            if (!p.WaitForExit(30000)) return "Настройка брандмауэра не завершилась за 30 секунд";
            return p.ExitCode == 0 ? null : $"Брандмауэр вернул код ошибки {p.ExitCode}";
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return "Запрос прав администратора отклонён";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}
