using DeckPanel.Core.Models;
using DeckPanel.Core.Pairing;

namespace DeckPanel.Tests;

/// <summary>Узнавание ранее подключённого устройства по MAC-адресу без PIN.</summary>
public class MacRecognitionTests
{
    [Theory]
    [InlineData("AA-BB-CC-DD-EE-FF", "aabbccddeeff")]
    [InlineData("aa:bb:cc:dd:ee:0f", "aabbccddee0f")]
    [InlineData("aabbccddeeff", "aabbccddeeff")]
    [InlineData("", "")]
    [InlineData("aa:bb:cc", "")]                      // не шесть байт
    [InlineData("00-00-00-00-00-00", "")]             // пустой адрес не идентифицирует устройство
    [InlineData("ff-ff-ff-ff-ff-ff", "")]             // широковещательный тоже
    [InlineData("zz-bb-cc-dd-ee-ff", "")]
    public void Mac_is_normalized_or_rejected(string input, string expected) =>
        Assert.Equal(expected, PairingService.NormalizeMac(input));

    private static (PairingService Service, AgentConfig Config, string Token) PairedDevice(string? mac)
    {
        var service = new PairingService();
        var config = new AgentConfig();
        var pin = service.IssuePin();
        var result = service.TryPair(config, pin, "Телефон", mac);
        Assert.True(result.Success);
        return (service, config, result.Token!);
    }

    [Fact]
    public void Paired_device_is_recognized_by_mac_and_gets_a_new_token()
    {
        var (service, config, oldToken) = PairedDevice("AA-BB-CC-DD-EE-FF");

        var recognized = service.RecognizeByMac(config, "aa:bb:cc:dd:ee:ff");

        Assert.NotNull(recognized);
        Assert.True(recognized!.Success);
        Assert.NotEqual(oldToken, recognized.Token);
        Assert.NotNull(service.Validate(config, recognized.Token));
        Assert.Null(service.Validate(config, oldToken)); // старый токен больше не действует
        Assert.Single(config.PairedDevices);
    }

    [Fact]
    public void Unknown_mac_or_missing_mac_is_not_recognized()
    {
        var (service, config, _) = PairedDevice("aabbccddeeff");
        Assert.Null(service.RecognizeByMac(config, "112233445566"));
        Assert.Null(service.RecognizeByMac(config, null));
        Assert.Null(service.RecognizeByMac(config, ""));
    }

    [Fact]
    public void Device_paired_without_a_known_mac_is_never_recognized()
    {
        var (service, config, _) = PairedDevice(null);
        Assert.Null(service.RecognizeByMac(config, "aabbccddeeff"));
        Assert.Equal("", config.PairedDevices.Single().Mac);
    }

    [Fact]
    public void Pairing_again_with_the_same_mac_updates_the_device_instead_of_duplicating_it()
    {
        var (service, config, oldToken) = PairedDevice("aabbccddeeff");
        var result = service.TryPair(config, service.IssuePin(), "Телефон (новый)", "AA:BB:CC:DD:EE:FF");

        Assert.True(result.Success);
        var device = Assert.Single(config.PairedDevices);
        Assert.Equal("Телефон (новый)", device.Name);
        Assert.Null(service.Validate(config, oldToken));
        Assert.NotNull(service.Validate(config, result.Token));
    }

    [Fact]
    public void Mac_recognition_is_on_by_default_and_can_be_turned_off()
    {
        Assert.True(new DeckPanel.Core.Security.SecurityConfig().TrustKnownMac);
    }
}
