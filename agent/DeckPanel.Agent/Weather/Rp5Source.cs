using DeckPanel.Core.Weather;

namespace DeckPanel.Agent.Weather;

internal sealed class Rp5Source : IWeatherSource, IDisposable
{
    private readonly Uri? _url;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 2_000_000 };

    public Rp5Source(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
            (uri.Host == "rp5.ru" || uri.Host.EndsWith(".rp5.ru", StringComparison.OrdinalIgnoreCase))) _url = uri;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("DeckPanel/0.3 (personal weather display)");
    }

    public async Task<WeatherReading?> FetchAsync(double latitude, double longitude, CancellationToken ct)
    {
        if (_url is null) return null;
        using var response = await _http.GetAsync(_url, ct);
        if (!response.IsSuccessStatusCode) return null;
        var html = await response.Content.ReadAsStringAsync(ct);
        return Rp5ForecastParser.Parse(html, DateTimeOffset.UtcNow, _url.AbsoluteUri);
    }

    public void Dispose() => _http.Dispose();
}
