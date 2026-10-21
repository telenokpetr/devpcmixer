using DeckPanel.Core.Config;
using DeckPanel.Core.Pairing;

namespace DeckPanel.Tests;

public class PairingServiceTests
{
    [Fact]
    public void Pair_with_correct_pin_issues_token_that_validates()
    {
        var cfg = ConfigStore.CreateDefault();
        var svc = new PairingService();
        var pin = svc.IssuePin();

        var result = svc.TryPair(cfg, pin, "Планшет");

        Assert.True(result.Success);
        Assert.NotNull(result.Token);
        Assert.Single(cfg.PairedDevices);
        Assert.NotEqual(result.Token, cfg.PairedDevices[0].TokenHash);
        Assert.NotNull(svc.Validate(cfg, result.Token));
        Assert.Null(svc.Validate(cfg, "wrong"));
        Assert.Null(svc.CurrentPin); // PIN одноразовый
    }

    [Fact]
    public void Wrong_pin_fails_and_locks_after_limit()
    {
        var cfg = ConfigStore.CreateDefault();
        var svc = new PairingService();
        var pin = svc.IssuePin();
        var wrong = pin == "000000" ? "111111" : "000000";

        Assert.Equal(3, svc.MaxFailedAttempts);
        Assert.Contains("2", svc.TryPair(cfg, wrong, "x").ErrorMessage);
        Assert.Equal("pin_invalid", svc.TryPair(cfg, wrong, "x").ErrorCode);
        Assert.Equal("pin_locked", svc.TryPair(cfg, wrong, "x").ErrorCode);
        // Верный PIN после блокировки тоже не принимается
        Assert.Equal("pin_locked", svc.TryPair(cfg, pin, "x").ErrorCode);
        Assert.Null(svc.CurrentPin);
        Assert.Empty(cfg.PairedDevices);
    }

    [Fact]
    public void Correct_pin_on_third_attempt_still_works()
    {
        var cfg = ConfigStore.CreateDefault();
        var svc = new PairingService();
        var pin = svc.IssuePin();
        var wrong = pin == "000000" ? "111111" : "000000";

        svc.TryPair(cfg, wrong, "x");
        svc.TryPair(cfg, wrong, "x");
        Assert.True(svc.TryPair(cfg, pin, "x").Success);
    }

    [Fact]
    public void New_pin_after_lock_resets_attempts()
    {
        var cfg = ConfigStore.CreateDefault();
        var svc = new PairingService();
        var pin = svc.IssuePin();
        var wrong = pin == "000000" ? "111111" : "000000";
        for (var i = 0; i < 3; i++) svc.TryPair(cfg, wrong, "x");

        var fresh = svc.IssuePin();
        Assert.True(svc.TryPair(cfg, fresh, "x").Success);
    }

    [Fact]
    public void Expired_pin_is_rejected()
    {
        var now = DateTimeOffset.UtcNow;
        var svc = new PairingService(() => now) { PinLifetime = TimeSpan.FromMinutes(1) };
        var pin = svc.IssuePin();
        now += TimeSpan.FromMinutes(2);

        Assert.Null(svc.CurrentPin);
        Assert.Equal("pin_expired", svc.TryPair(ConfigStore.CreateDefault(), pin, "x").ErrorCode);
    }
}
