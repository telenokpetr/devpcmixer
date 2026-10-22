using System.Text.Json;
using DeckPanel.Core.Models;

namespace DeckPanel.Tests;

public class AppearanceTests
{
    [Fact]
    public void ReadsCamelCaseSettingsFromClients()
    {
        using var doc = JsonDocument.Parse("""{"scheme":"gs-rainbow","saverStyle":"theme","numerals":"arabic","animatedBg":false}""");
        var value = PanelSettingsValidation.ReadAppearance(doc.RootElement);
        Assert.Equal("gs-rainbow", value.Scheme);
        Assert.Equal("theme", value.SaverStyle);
        Assert.Equal("arabic", value.Numerals);
        Assert.False(value.AnimatedBg);
    }

    [Theory]
    [InlineData("""{"scheme":"Bad Theme","saverStyle":"theme","numerals":"roman"}""")]
    [InlineData("""{"scheme":"brass","saverStyle":"<script>","numerals":"roman"}""")]
    [InlineData("""{"scheme":"brass","saverStyle":"theme","numerals":"klingon"}""")]
    [InlineData("""{"scheme":"","saverStyle":"theme","numerals":"roman"}""")]
    public void RejectsUnexpectedValues(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Throws<ArgumentException>(() => PanelSettingsValidation.ReadAppearance(doc.RootElement));
    }

    [Fact]
    public void AppearanceIsOptionalInConfig() => Assert.Null(new AgentConfig().Appearance);
}
