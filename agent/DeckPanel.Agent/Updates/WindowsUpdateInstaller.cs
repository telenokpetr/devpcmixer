using System.Diagnostics;
using DeckPanel.Core.Updates;

namespace DeckPanel.Agent.Updates;

/// <summary>Запускает установщик в тихом режиме (он закроет агент) и после установки открывает агент снова.</summary>
internal sealed class WindowsUpdateInstaller : IUpdateInstaller
{
    public void Install(string installerPath)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Путь агента неизвестен");
        // /CLOSEAPPLICATIONS закрывает работающий агент; после установки запускаем его заново
        var command = $"\"\"{installerPath}\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS\" & start \"\" \"{exe}\"";
        _ = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + command) { UseShellExecute = false, CreateNoWindow = true })
            ?? throw new InvalidOperationException("Не удалось запустить установщик");
    }
}
