using DeckPanel.Core.Weather;

namespace DeckPanel.Tests;

public class Rp5ForecastTests
{
    private const string Url = "https://rp5.ru/Погода_в_Саратове";
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-20T11:40:00+04:00");
    private static string Row(string label, params string[] cells) => "<tr><td>" + label + "</td>" + string.Concat(cells.Select(c => "<td>" + c + "</td>")) + "<td class='title'>label</td></tr>";
    private static string Unit(string css, string value) => $"<div class='{css}'>{value}</div>";
    private static string Fixture() => """
        <script>var gmtAdd = 14400000; var Dphp = 1792480678;</script>
        <div id='archiveString'>+66.4</div><table id='forecastTable'><tr><td>+99</td></tr></table>
        <table id='forecastTable_1_3'>
        <tr class='forecastDate'><td colspan='3'>Сегодня, вторник, 20 октября</td><td colspan='2'>Завтра, среда, 21 октября</td></tr>
        <tr class='forecastTime'><td class='title'>Время</td><td>12</td><td>13</td><td>00</td><td class='title'>Время</td></tr>
        """ +
        Row("<a class='t_temperature'>Температура</a>", Unit("t_0", "+<span></span>9") + Unit("t_1", "48"), Unit("t_0", "+10"), Unit("t_0", "−3,5")) +
        Row("<a class='f_temperature'>Ощущается</a>", Unit("t_0", "+7"), Unit("t_0", "8"), Unit("t_0", "-5")) +
        Row("<a class='t_wind_velocity'>Ветер</a>", Unit("wv_0", "4") + Unit("wv_1", "14"), Unit("wv_0", "0"), Unit("wv_0", "2")) +
        Row("<a href='/docs/descript/ru#6'>Влажность</a>", "41", "37", "88") +
        Row("<span class='pr_0'>Осадки</span>", "<div class='pr_0' onmouseover=\"tooltip(this, 'Явления погоды отсутствуют')\"><div class='wp_0'></div></div>", Unit("pr_0", "0.5"), Unit("pr_0", "0")) +
        Row("<a class='t_cloud_cover'>Облачность</a>", "<div class='cc_0'><div class='cd0'></div></div>", "<div class='cc_0'><div class='cd3'></div></div>", "<div class='cc_0'><div class='cn2'></div></div>") +
        Row("<a class='t_pressure'>Давление</a>", Unit("p_0", "773") + Unit("p_3", "1031"), Unit("p_0", "772"), Unit("p_0", "771")) + "</table>";

    [Fact]
    public void Selects_hourly_metric_forecast_and_never_the_sensor_daily_high_or_fahrenheit()
    {
        var reading = Rp5ForecastParser.Parse(Fixture(), Now, Url)!;
        Assert.NotNull(reading);
        Assert.Equal(9, reading.Temperature); Assert.Equal(7, reading.FeelsLike);
        Assert.Equal(4, reading.Wind); Assert.Equal(41, reading.Humidity); Assert.Equal(0, reading.Precipitation);
        Assert.Equal(0, reading.Code); Assert.Equal(773, reading.PressureMmHg);
        Assert.Equal("RP5", reading.Source); Assert.Equal(Url, reading.SourceUrl);
        Assert.Equal(DateTimeOffset.Parse("2026-10-20T12:00:00+04:00"), reading.ForecastAt);
    }

    [Fact]
    public void Uses_current_hour_when_present_and_handles_midnight_and_negative_comma_values()
    {
        Assert.Equal(9, Rp5ForecastParser.Parse(Fixture(), Now.AddHours(1), Url)!.Temperature);
        var midnight = Rp5ForecastParser.Parse(Fixture(), DateTimeOffset.Parse("2026-10-21T00:20:00+04:00"), Url)!;
        Assert.Equal(-3.5, midnight.Temperature); Assert.Equal(-5, midnight.FeelsLike);
        Assert.Equal(21, midnight.ForecastAt!.Value.Day);
    }

    [Fact]
    public void Missing_metric_cells_broken_alignment_and_out_of_range_forecasts_are_rejected()
    {
        Assert.Null(Rp5ForecastParser.Parse(Fixture().Replace("class='t_0'", "class='t_1'"), Now, Url));
        Assert.Null(Rp5ForecastParser.Parse(Fixture().Replace("colspan='3'", "colspan='4'"), Now, Url));
        Assert.Null(Rp5ForecastParser.Parse(Fixture(), Now.AddDays(3), Url));
        Assert.Null(Rp5ForecastParser.Parse("<html>captcha or changed layout</html>", Now, Url));
    }

    [Fact]
    public void Optional_data_is_not_fabricated_and_unknown_precipitation_is_not_reported_as_clear()
    {
        var input = Fixture().Replace("class='f_temperature'", "class='missing'").Replace("href='/docs/descript/ru#6'", "href='missing'");
        var reading = Rp5ForecastParser.Parse(input, Now.AddHours(2), Url)!;
        Assert.Null(reading.FeelsLike); Assert.Null(reading.Humidity);
        Assert.Equal(0, reading.Wind); Assert.Equal(.5, reading.Precipitation); Assert.Equal(-1, reading.Code);
    }

    [Fact]
    public void Cloud_and_precipitation_descriptions_map_without_running_inline_scripts()
    {
        var input = Fixture().Replace("'Явления погоды отсутствуют'", "'Слабый дождь'");
        Assert.Equal(61, Rp5ForecastParser.Parse(input, Now, Url)!.Code);
        input = Fixture().Replace("<div class='cd0'>", "<div class='cd4' onmouseover=\"tooltip(this, '<b>Облачно с прояснениями</b>')\">");
        Assert.Equal(2, Rp5ForecastParser.Parse(input, Now, Url)!.Code);
    }

    [Fact]
    public void Forecast_calendar_handles_new_year_even_when_first_column_is_tomorrow()
    {
        var now = DateTimeOffset.Parse("2026-12-31T23:40:00+04:00");
        var input = Fixture().Replace("1792480678", now.ToUnixTimeSeconds().ToString())
            .Replace("20 октября", "1 января").Replace("21 октября", "2 января").Replace("<td>12</td>", "<td>00</td>").Replace("<td>13</td>", "<td>01</td>");
        Assert.Equal(DateTimeOffset.Parse("2027-01-01T00:00:00+04:00"), Rp5ForecastParser.Parse(input, now, Url)!.ForecastAt);
    }

    [Fact]
    public void Auto_provider_preserves_custom_locations_and_supports_explicit_open_meteo()
    {
        Assert.True(new WeatherConfig().UsesRp5);
        Assert.False(new WeatherConfig { Latitude = 55.75, Longitude = 37.62 }.UsesRp5);
        Assert.False(new WeatherConfig { Provider = "open-meteo" }.UsesRp5);
        Assert.True(new WeatherConfig { Provider = "rp5", Latitude = 55.75 }.UsesRp5);
    }
}
