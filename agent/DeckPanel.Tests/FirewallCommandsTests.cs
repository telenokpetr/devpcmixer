using DeckPanel.Core.Security;

namespace DeckPanel.Tests;

public class FirewallCommandsTests
{
    [Fact]
    public void Add_command_replaces_old_rules_and_limits_them_to_private_networks()
    {
        var cmd = FirewallCommands.AddCommandLine(4780, 4781);
        Assert.Contains("delete rule name=\"DeckPanel TCP\"", cmd);
        Assert.Contains("add rule name=\"DeckPanel TCP\" dir=in action=allow protocol=TCP localport=4780 profile=private", cmd);
        Assert.Contains("add rule name=\"DeckPanel UDP\" dir=in action=allow protocol=UDP localport=4781 profile=private", cmd);
        Assert.DoesNotContain("profile=any", cmd);
        Assert.DoesNotContain("profile=public", cmd);
        Assert.True(cmd.IndexOf("delete", StringComparison.Ordinal) < cmd.IndexOf("add rule", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0, 4781)]
    [InlineData(4780, 70000)]
    [InlineData(-1, 4781)]
    public void Add_command_rejects_invalid_ports(int port, int discovery)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FirewallCommands.AddCommandLine(port, discovery));
    }

    [Fact]
    public void Show_command_needs_no_elevation_and_names_the_tcp_rule()
    {
        Assert.Equal("advfirewall firewall show rule name=\"DeckPanel TCP\"", FirewallCommands.ShowTcpArguments());
    }
}
