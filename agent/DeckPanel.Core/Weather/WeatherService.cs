using DeckPanel.Core.Models;

namespace DeckPanel.Core.Weather;

/// <summary>Периодически запрашивает погоду и сообщает панелям. Ошибка сети не страшна: остаётся последнее значение, повтор через две минуты.</summary>
public sealed class WeatherService : IDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(2);

    private readonly AgentConfig _agent;
    private readonly object _sync;
    private readonly IWeatherSource _source;
    private readonly CancellationTokenSource _cts = new();
    private WeatherInfo? _current;
    private Task? _loop;

    public event Action<WeatherInfo>? Changed;

    public WeatherService(AgentConfig agent, object sync, IWeatherSource source)
    {
        _agent = agent;
        _sync = sync;
        _source = source;
    }

    public WeatherInfo? Current { get { lock (_sync) return _current; } }

    public void Start()
    {
        if (_loop is not null) return;
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    /// <summary>Один запрос. true, если погода получена.</summary>
    public async Task<bool> RefreshAsync(CancellationToken ct = default)
    {
        WeatherConfig cfg;
        lock (_sync) { _agent.Weather.Clamp(); cfg = _agent.Weather; }
        if (!cfg.Enabled) return false;

        (double Temperature, int Code, double Wind)? result;
        try { result = await _source.FetchAsync(cfg.Latitude, cfg.Longitude, ct); }
        catch (Exception) { return false; }
        if (result is not { } r) return false;

        var info = new WeatherInfo(cfg.City, Math.Round(r.Temperature, 1), r.Code, WeatherCodes.Describe(r.Code), Math.Round(r.Wind, 1), DateTimeOffset.UtcNow);
        bool changed;
        lock (_sync)
        {
            changed = _current is null || _current.Temperature != info.Temperature || _current.Code != info.Code || _current.WindSpeed != info.WindSpeed || _current.City != info.City;
            _current = info;
        }
        if (changed) Changed?.Invoke(info);
        return true;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            bool ok = await RefreshAsync(ct);
            int minutes;
            lock (_sync) minutes = _agent.Weather.RefreshMinutes;
            try { await Task.Delay(ok ? TimeSpan.FromMinutes(minutes) : RetryDelay, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    public void Dispose() => _cts.Cancel();
}
