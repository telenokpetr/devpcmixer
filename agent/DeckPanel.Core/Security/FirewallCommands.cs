namespace DeckPanel.Core.Security;

/// <summary>
/// Команды netsh для правил брандмауэра Windows, которые пускают панель с телефона и планшета в домашней сети.
/// Только частная сеть: в общественной (кафе, гостиница) порт остаётся закрытым. Имена те же, что у установщика.
/// </summary>
public static class FirewallCommands
{
    public const string TcpRuleName = "DeckPanel TCP";
    public const string UdpRuleName = "DeckPanel UDP";

    /// <summary>Команда показа правила: код выхода 0, если правило есть. Права администратора не нужны.</summary>
    public static string ShowTcpArguments() => $"advfirewall firewall show rule name=\"{TcpRuleName}\"";

    /// <summary>
    /// Командная строка для cmd /c: удаляет старые правила и создаёт заново, поэтому повторный запуск не плодит дубликаты
    /// и подхватывает смену порта. Порты это числа, подставить в команду постороннее нельзя.
    /// </summary>
    public static string AddCommandLine(int port, int discoveryPort)
    {
        ValidatePort(port);
        ValidatePort(discoveryPort);
        return string.Join(" & ",
            $"netsh advfirewall firewall delete rule name=\"{TcpRuleName}\"",
            $"netsh advfirewall firewall delete rule name=\"{UdpRuleName}\"",
            $"netsh advfirewall firewall add rule name=\"{TcpRuleName}\" dir=in action=allow protocol=TCP localport={port} profile=private",
            $"netsh advfirewall firewall add rule name=\"{UdpRuleName}\" dir=in action=allow protocol=UDP localport={discoveryPort} profile=private");
    }

    private static void ValidatePort(int port)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port), port, "Порт должен быть от 1 до 65535");
    }
}
