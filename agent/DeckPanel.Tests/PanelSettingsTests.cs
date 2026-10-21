using System.Text.Json;
using DeckPanel.Core.Models;

namespace DeckPanel.Tests;

public sealed class PanelSettingsTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();
    [Theory]
    [InlineData("/s", "show")][InlineData("-S", "show")][InlineData("/c:123", "configure")]
    [InlineData("/p:123", "preview")][InlineData("/p", "invalid")][InlineData("/p:-1", "invalid")]
    [InlineData("/unknown", "invalid")][InlineData("/p:not-a-handle", "invalid")]
    public void WindowsArgumentsAreBounded(string arg,string mode) => Assert.Equal(mode,ScreensaverArguments.Parse(new[]{arg}).Mode);
    [Fact] public void PreviewSupportsSeparateParent() { var args=ScreensaverArguments.Parse(new[]{"/P","4294967296"});Assert.Equal("preview",args.Mode);Assert.Equal(4294967296,args.Parent); }
    [Fact] public void NoArgumentsConfigureOnly() => Assert.Equal("configure",ScreensaverArguments.Parse(Array.Empty<string>()).Mode);
    [Fact] public void WeatherAcceptsExistingForecastDefaults() { var cfg=PanelSettingsValidation.ReadWeather(Json("{}"));Assert.Equal("auto",cfg.Provider);Assert.Equal(15,cfg.RefreshMinutes); }
    [Theory]
    [InlineData("{\"city\":\"\"}")][InlineData("{\"latitude\":91}")][InlineData("{\"longitude\":-181}")]
    [InlineData("{\"refreshMinutes\":1}")][InlineData("{\"provider\":\"unknown\"}")]
    [InlineData("{\"rp5Url\":\"https://rp5.ru.evil.example/\"}")]
    [InlineData("{\"rp5Url\":\"http://rp5.ru/\"}")][InlineData("{\"rp5Url\":\"https://localhost/\"}")]
    public void WeatherRejectsInvalidSettingsAndArbitraryUrls(string json) => Assert.Throws<ArgumentException>(()=>PanelSettingsValidation.ReadWeather(Json(json)));
    [Fact] public void SettingsCannotEditSecurity() => Assert.Throws<JsonException>(()=>PanelSettingsValidation.ReadScreensaver(Json("{\"security\":{\"allowLan\":true}}")));
    [Fact] public void FeedContractHasNoAuthenticationOrCommands()
    {
        var snapshot=new ScreensaverSnapshot(new(),null,new Dictionary<string,double?>{{"cpu.load",null}},null);
        var json=JsonSerializer.Serialize(snapshot);
        Assert.DoesNotContain("Token",json);Assert.DoesNotContain("Paired",json);Assert.DoesNotContain("Security",json);
        Assert.Contains("null",json);
    }
}
