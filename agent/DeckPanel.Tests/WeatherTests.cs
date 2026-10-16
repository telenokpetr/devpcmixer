using DeckPanel.Core.Models;
using DeckPanel.Core.Weather;
using Xunit;

namespace DeckPanel.Tests;

public class WeatherTests
{
    private sealed class FakeSource : IWeatherSource
    {
        public (double, int, double)? Result = (16.4, 2, 3.2);
        public bool Throw;
        public int Calls;
        public double Lat, Lon;

        public Task<(double Temperature, int Code, double Wind)?> FetchAsync(double latitude, double longitude, CancellationToken ct)
        {
            Calls++;
            Lat = latitude; Lon = longitude;
            if (Throw) throw new InvalidOperationException("нет сети");
            return Task.FromResult(Result);
        }
    }

    [Fact]
    public void Default_location_is_saratov()
    {
        var cfg = new AgentConfig();
        Assert.Equal("Saratov", cfg.Weather.City);
        Assert.InRange(cfg.Weather.Latitude, 51.4, 51.7);
        Assert.InRange(cfg.Weather.Longitude, 45.9, 46.2);
        Assert.True(cfg.Weather.Enabled);
    }

    [Fact]
    public async Task Refresh_publishes_weather_for_the_configured_place_and_reports_changes_once()
    {
        var src = new FakeSource();
        var svc = new WeatherService(new AgentConfig(), new object(), src);
        var seen = new List<WeatherInfo>();
        svc.Changed += seen.Add;

        Assert.True(await svc.RefreshAsync());
        Assert.True(await svc.RefreshAsync());                 // то же значение: повторного сообщения нет

        Assert.Single(seen);
        Assert.Equal("Saratov", seen[0].City);
        Assert.Equal(16.4, seen[0].Temperature);
        Assert.Equal("CLOUDY", seen[0].Condition);
        Assert.InRange(src.Lat, 51.4, 51.7);

        src.Result = (17.0, 61, 5);
        await svc.RefreshAsync();
        Assert.Equal(2, seen.Count);
        Assert.Equal("RAIN", svc.Current!.Condition);
    }

    [Fact]
    public async Task Network_failure_keeps_the_last_value_and_disabled_means_no_requests()
    {
        var src = new FakeSource();
        var agent = new AgentConfig();
        var svc = new WeatherService(agent, new object(), src);
        await svc.RefreshAsync();

        src.Throw = true;
        Assert.False(await svc.RefreshAsync());
        Assert.NotNull(svc.Current);

        agent.Weather.Enabled = false;
        src.Calls = 0;
        Assert.False(await svc.RefreshAsync());
        Assert.Equal(0, src.Calls);
    }

    [Theory]
    [InlineData(0, "CLEAR")]
    [InlineData(45, "FOG")]
    [InlineData(73, "SNOW")]
    [InlineData(95, "STORM")]
    public void Wmo_codes_have_short_descriptions(int code, string expected) => Assert.Equal(expected, WeatherCodes.Describe(code));

    [Fact]
    public void Broken_coordinates_are_replaced_with_defaults()
    {
        var cfg = new WeatherConfig { Latitude = 500, Longitude = double.NaN, RefreshMinutes = 0 };
        cfg.Clamp();
        Assert.InRange(cfg.Latitude, 51.4, 51.7);
        Assert.InRange(cfg.Longitude, 45.9, 46.2);
        Assert.Equal(5, cfg.RefreshMinutes);
    }
}
