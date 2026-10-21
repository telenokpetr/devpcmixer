using System.Globalization;
using System.Text.Json;
using DeckPanel.Core.Weather;

namespace DeckPanel.Agent.Weather;

/// <summary>Погода из Open-Meteo (без ключа). В запрос уходят только координаты из настроек, адрес ПК никуда не передаётся.</summary>
internal sealed class OpenMeteoSource : IWeatherSource, IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public async Task<WeatherReading?> FetchAsync(double latitude, double longitude, CancellationToken ct)
    {
        var inv = CultureInfo.InvariantCulture;
        var url = string.Create(inv, $"https://api.open-meteo.com/v1/forecast?latitude={latitude:0.####}&longitude={longitude:0.####}&current=temperature_2m,weather_code,wind_speed_10m,apparent_temperature,relative_humidity_2m,precipitation&wind_speed_unit=ms");
        using var response = await _http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode) return null;
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("current", out var cur)) return null;
        if (!cur.TryGetProperty("temperature_2m", out var t) || !t.TryGetDouble(out var temp)) return null;
        var code = cur.TryGetProperty("weather_code", out var c) && c.TryGetInt32(out var ci) ? ci : 0;
        var wind = cur.TryGetProperty("wind_speed_10m", out var w) && w.TryGetDouble(out var wd) ? wd : 0;
        double? Read(string key) => cur.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && double.IsFinite(n) ? n : null;
        return new WeatherReading(temp, code, wind, Read("apparent_temperature"), Read("relative_humidity_2m"), Read("precipitation"));
    }

    public void Dispose() => _http.Dispose();
}
