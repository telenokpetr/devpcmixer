using DeckPanel.Core.State;
using DeckPanel.Core.Weather;

namespace DeckPanel.Agent.Weather;

internal sealed class ConfiguredWeatherSource(AgentState state) : IWeatherSource
{
    public async Task<WeatherReading?> FetchAsync(double latitude, double longitude, CancellationToken ct)
    {
        bool rp5; string url;
        lock (state.SyncRoot) { rp5 = state.Config.Weather.UsesRp5; url = state.Config.Weather.Rp5Url; }
        if (rp5) { using var source = new Rp5Source(url); return await source.FetchAsync(latitude, longitude, ct); }
        using var open = new OpenMeteoSource(); return await open.FetchAsync(latitude, longitude, ct);
    }
}
