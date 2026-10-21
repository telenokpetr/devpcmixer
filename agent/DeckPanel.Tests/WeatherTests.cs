using DeckPanel.Core.Models;
using DeckPanel.Core.Weather;
using Xunit;

namespace DeckPanel.Tests;

public class WeatherTests
{
    private sealed class FakeSource : IWeatherSource
    {
        public WeatherReading? Result = new(16.4, 2, 3.2);
        public bool Throw;
        public int Calls;
        public double Lat, Lon;

        public Task<WeatherReading?> FetchAsync(double latitude, double longitude, CancellationToken ct)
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
    public async Task Refresh_publishes_weather_and_refreshes_freshness_even_when_values_are_unchanged()
    {
        var src = new FakeSource();
        var svc = new WeatherService(new AgentConfig(), new object(), src);
        var seen = new List<WeatherInfo>();
        svc.Changed += seen.Add;

        Assert.True(await svc.RefreshAsync());
        Assert.True(await svc.RefreshAsync());                 // even unchanged values renew the client's freshness timestamp

        Assert.Equal(2, seen.Count);
        Assert.Equal(svc.Current!.UpdatedAt, seen[^1].UpdatedAt);
        Assert.Equal("Saratov", seen[0].City);
        Assert.Equal(16.4, seen[0].Temperature);
        Assert.Equal("CLOUDY", seen[0].Condition);
        Assert.InRange(src.Lat, 51.4, 51.7);

        src.Result = new(17.0, 61, 5);
        await svc.RefreshAsync();
        Assert.Equal(3, seen.Count);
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

    [Fact]
    public async Task Humidity_and_feels_like_changes_are_published_even_when_temperature_is_unchanged()
    {
        var src = new FakeSource { Result = new(15, 3, 2, 12, 70, .2) };
        using var svc = new WeatherService(new AgentConfig(), new object(), src);
        var seen = new List<WeatherInfo>();
        svc.Changed += seen.Add;
        await svc.RefreshAsync();
        src.Result = src.Result with { Humidity = 80, FeelsLike = 11 };
        await svc.RefreshAsync();
        Assert.Equal(2, seen.Count);
        Assert.Equal(80, svc.Current!.Humidity);
        Assert.Equal(.2, svc.Current.Precipitation);
    }

    [Fact]
    public async Task Forecast_provenance_and_pressure_survive_service_and_protocol()
    {
        var forecastAt = DateTimeOffset.Parse("2026-10-20T12:00:00+04:00");
        var src = new FakeSource { Result = new(9, 0, 4, 7, 41, 0, "RP5", "https://rp5.ru/Погода_в_Саратове", forecastAt, 773) };
        using var svc = new WeatherService(new AgentConfig(), new object(), src);
        await svc.RefreshAsync();
        var message = DeckPanel.Core.Protocol.WeatherMessage.From(svc.Current!);
        Assert.Equal("RP5", message.Source); Assert.Equal(forecastAt, message.ForecastAt);
        Assert.Equal(773, message.PressureMmHg); Assert.Equal(svc.Current!.UpdatedAt, message.UpdatedAt);
    }
}
