using System.Net;
using DeckPanel.Core.Security;

namespace DeckPanel.Tests;

public class SecurityTests
{
    // ------------------------------------------------------------ Origin: страница чужого сайта

    [Theory]
    [InlineData("http://evil.example", "localhost:4780")]            // чужой сайт открывает ws://localhost:4780
    [InlineData("https://evil.example", "192.168.1.20:4780")]      // то же на адрес ПК в сети
    [InlineData("http://localhost:3000", "localhost:4780")]        // другой локальный сайт на другом порту
    [InlineData("http://localhost", "localhost:4780")]             // тот же хост, но другой порт
    [InlineData("null", "localhost:4780")]                         // песочница, file://, data:
    [InlineData("file://", "localhost:4780")]
    [InlineData("chrome-extension://abcdef", "localhost:4780")]
    [InlineData("http://localhost:4780.evil.example", "localhost:4780")] // префиксный обман
    [InlineData("not a url", "localhost:4780")]
    public void Foreign_or_malformed_origin_is_rejected(string origin, string host) =>
        Assert.False(RequestGuard.IsOriginAllowed(origin, host));

    [Theory]
    [InlineData("http://localhost:4780", "localhost:4780")]
    [InlineData("http://LOCALHOST:4780", "localhost:4780")]
    [InlineData("http://192.168.1.20:4780", "192.168.1.20:4780")]
    [InlineData("http://[::1]:4780", "[::1]:4780")]
    [InlineData("https://deck.local", "deck.local")]                // порт по умолчанию 443
    [InlineData("http://deck.local", "deck.local:80")]
    public void Same_origin_is_allowed(string origin, string host) =>
        Assert.True(RequestGuard.IsOriginAllowed(origin, host));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_origin_means_a_non_browser_client_and_is_allowed(string? origin) =>
        Assert.True(RequestGuard.IsOriginAllowed(origin, "localhost:4780"));

    [Fact]
    public void Origin_with_a_missing_host_is_rejected() =>
        Assert.False(RequestGuard.IsOriginAllowed("http://localhost:4780", null));

    // ------------------------------------------------------------ Host: DNS rebinding

    [Theory]
    [InlineData("localhost")]
    [InlineData("localhost:4780")]
    [InlineData("app.localhost:4780")]
    [InlineData("127.0.0.1:4780")]
    [InlineData("192.168.0.15:4780")]
    [InlineData("[::1]:4780")]
    [InlineData("[fe80::1]")]
    [InlineData("MYPC:4780")]
    [InlineData("mypc.local:4780")]
    public void Known_hosts_are_allowed(string host) =>
        Assert.True(RequestGuard.IsHostAllowed(host, "MyPC"));

    [Theory]
    [InlineData("attacker.example:4780")]       // DNS rebinding: чужое имя на время указывает на 127.0.0.1
    [InlineData("rebind.attacker.com")]
    [InlineData("localhost.evil.com:4780")]
    [InlineData("evil.com/localhost")]
    [InlineData("user@localhost")]
    [InlineData("localhost:notaport")]
    [InlineData("localhost:99999")]
    [InlineData("::1")]                          // IPv6 без скобок в Host недопустим
    [InlineData("[::1")]
    [InlineData("")]
    [InlineData(null)]
    public void Unknown_or_malformed_hosts_are_rejected(string? host) =>
        Assert.False(RequestGuard.IsHostAllowed(host, "MyPC"));

    [Fact]
    public void Extra_hosts_from_config_are_allowed_case_insensitively()
    {
        Assert.False(RequestGuard.IsHostAllowed("deck.home.arpa:4780", "MyPC"));
        Assert.True(RequestGuard.IsHostAllowed("DECK.home.arpa:4780", "MyPC", new[] { "deck.home.arpa" }));
    }

    // ------------------------------------------------------------ доверие к localhost

    [Fact]
    public void Loopback_is_trusted_only_when_not_elevated_and_enabled()
    {
        var cfg = new SecurityConfig();
        Assert.True(AuthPolicy.IsLocalTrusted(IPAddress.Loopback, false, cfg));
        Assert.True(AuthPolicy.IsLocalTrusted(IPAddress.IPv6Loopback, false, cfg));
        Assert.True(AuthPolicy.IsLocalTrusted(IPAddress.Loopback.MapToIPv6(), false, cfg));

        Assert.False(AuthPolicy.IsLocalTrusted(IPAddress.Loopback, true, cfg)); // агент от администратора
        Assert.False(AuthPolicy.IsLocalTrusted(IPAddress.Loopback, false, new SecurityConfig { TrustLocalhost = false }));
    }

    [Fact]
    public void Remote_addresses_are_never_trusted()
    {
        var cfg = new SecurityConfig();
        Assert.False(AuthPolicy.IsLocalTrusted(IPAddress.Parse("192.168.1.50"), false, cfg));
        Assert.False(AuthPolicy.IsLocalTrusted(IPAddress.Parse("8.8.8.8"), false, cfg));
        Assert.False(AuthPolicy.IsLocalTrusted(null, false, cfg));
    }

    // ------------------------------------------------------------ прямой запуск действий

    [Theory]
    [InlineData("hotkey")]
    [InlineData("launch")]
    [InlineData("system.lock")]
    [InlineData("system.sleep")]
    [InlineData("builtin:launch")]           // обход через псевдоним
    [InlineData("BUILTIN.HOTKEY")]
    [InlineData("system:lock")]
    [InlineData("")]
    [InlineData("unknown.thing")]
    public void Dangerous_or_unknown_actions_cannot_be_run_directly(string type) =>
        Assert.False(ActionPolicy.IsSafeForDirectRun(type));

    [Theory]
    [InlineData("audio.mute_all")]
    [InlineData("audio:toggle_link")]
    [InlineData("navigation.page")]
    [InlineData("media.play_pause")]
    [InlineData("obs.scene")]
    [InlineData("metric.cpu_load")]
    public void Harmless_actions_can_be_run_directly(string type) =>
        Assert.True(ActionPolicy.IsSafeForDirectRun(type));

    [Fact]
    public void Discord_actions_run_directly_but_client_parameters_are_dropped()
    {
        var evil = new Dictionary<string, string> { ["hotkey"] = "Win+R", ["keys"] = "Ctrl+Alt+Delete" };

        Assert.True(ActionPolicy.TryPrepareDirectRun("discord:mute_toggle", evil, out var type, out var safe));

        Assert.Equal("discord.mute_toggle", type);
        Assert.Empty(safe);
    }

    [Fact]
    public void Safe_actions_keep_their_parameters()
    {
        var p = new Dictionary<string, string> { ["scene"] = "Game" };

        Assert.True(ActionPolicy.TryPrepareDirectRun("obs:scene_switch", p, out var type, out var safe));

        Assert.Equal("obs.scene_switch", type);
        Assert.Equal("Game", safe["scene"]);
    }

    [Theory]
    [InlineData("hotkey")]
    [InlineData("builtin:launch")]
    [InlineData("system.sleep")]
    public void Prepare_refuses_dangerous_actions(string type) =>
        Assert.False(ActionPolicy.TryPrepareDirectRun(type, new Dictionary<string, string>(), out _, out _));

    [Fact]
    public void Normalize_matches_the_aliases_used_by_the_actions_service()
    {
        Assert.Equal("audio.link_toggle", ActionPolicy.Normalize("audio:link_toggle"));
        Assert.Equal("launch", ActionPolicy.Normalize("builtin:LAUNCH"));
    }

    // ------------------------------------------------------------ адрес OBS

    [Theory]
    [InlineData("ws://localhost:4455")]
    [InlineData("ws://127.0.0.1:4455")]
    [InlineData("ws://192.168.1.10:4455")]
    [InlineData("ws://10.0.0.5:4455")]
    [InlineData("ws://172.20.1.1:4455")]
    [InlineData("ws://[::1]:4455")]
    [InlineData("wss://streampc:4455")]
    [InlineData("ws://streampc.local:4455")]
    public void Local_obs_addresses_are_allowed(string url) =>
        Assert.True(UrlPolicy.IsAllowedObsUrl(url));

    [Theory]
    [InlineData("ws://attacker.example:4455")]
    [InlineData("ws://8.8.8.8:4455")]
    [InlineData("ws://172.32.0.1:4455")]       // за пределами частного диапазона 172.16/12
    [InlineData("http://localhost:4455")]      // не WebSocket
    [InlineData("ws://user:pass@localhost:4455")]
    [InlineData("localhost:4455")]
    [InlineData("")]
    [InlineData(null)]
    public void Public_or_malformed_obs_addresses_are_rejected(string? url) =>
        Assert.False(UrlPolicy.IsAllowedObsUrl(url));

    [Fact]
    public void Overlong_obs_url_is_rejected() =>
        Assert.False(UrlPolicy.IsAllowedObsUrl("ws://localhost/" + new string('a', 300)));
}
