namespace DeckPanel.Core.Weather;

/// <summary>Погода для заставки и виджетов. По умолчанию Саратов; координаты можно поменять в config.json.</summary>
public sealed class WeatherConfig
{
    public bool Enabled { get; set; } = true;
    public string City { get; set; } = "Saratov";
    public double Latitude { get; set; } = 51.5336;
    public double Longitude { get; set; } = 46.0343;
    public int RefreshMinutes { get; set; } = 15;
    public string Provider { get; set; } = "auto";
    public string Rp5Url { get; set; } = "https://rp5.ru/Погода_в_Саратове";
    [System.Text.Json.Serialization.JsonIgnore]
    public bool UsesRp5 => string.Equals(Provider, "rp5", StringComparison.OrdinalIgnoreCase) ||
        (string.Equals(Provider, "auto", StringComparison.OrdinalIgnoreCase) && Math.Abs(Latitude - 51.5336) < .05 && Math.Abs(Longitude - 46.0343) < .05);

    public void Clamp()
    {
        if (!double.IsFinite(Latitude) || Latitude is < -90 or > 90) Latitude = 51.5336;
        if (!double.IsFinite(Longitude) || Longitude is < -180 or > 180) Longitude = 46.0343;
        RefreshMinutes = Math.Clamp(RefreshMinutes, 5, 180);
        if (string.IsNullOrWhiteSpace(City)) City = "City";
        if (string.IsNullOrWhiteSpace(Provider) || !(Provider.Equals("auto", StringComparison.OrdinalIgnoreCase) || Provider.Equals("rp5", StringComparison.OrdinalIgnoreCase) || Provider.Equals("open-meteo", StringComparison.OrdinalIgnoreCase))) Provider = "auto";
        if (string.IsNullOrWhiteSpace(Rp5Url)) Rp5Url = "https://rp5.ru/Погода_в_Саратове";
    }
}

/// <summary>Текущая погода: температура в °C, код WMO, короткое английское описание для точечного шрифта и ветер м/с.</summary>
public sealed record WeatherInfo(string City, double Temperature, int Code, string Condition, double WindSpeed, DateTimeOffset UpdatedAt,
    double? FeelsLike = null, double? Humidity = null, double? Precipitation = null,
    string Source = "Open-Meteo", string SourceUrl = "https://open-meteo.com/", DateTimeOffset? ForecastAt = null, double? PressureMmHg = null);

public sealed record WeatherReading(double Temperature, int Code, double Wind,
    double? FeelsLike = null, double? Humidity = null, double? Precipitation = null,
    string Source = "Open-Meteo", string SourceUrl = "https://open-meteo.com/", DateTimeOffset? ForecastAt = null, double? PressureMmHg = null);

public static class WeatherCodes
{
    /// <summary>Описание по коду WMO (Open-Meteo): одно слово заглавными, чтобы помещалось в точечный шрифт.</summary>
    public static string Describe(int code) => code switch
    {
        -1 => "UNKNOWN",
        0 => "CLEAR",
        1 => "MOSTLY CLEAR",
        2 => "CLOUDY",
        3 => "OVERCAST",
        45 or 48 => "FOG",
        >= 51 and <= 57 => "DRIZZLE",
        >= 61 and <= 67 => "RAIN",
        >= 71 and <= 77 => "SNOW",
        >= 80 and <= 82 => "SHOWERS",
        85 or 86 => "SNOW",
        >= 95 => "STORM",
        _ => "CLOUDY",
    };
}

/// <summary>Источник погоды. Отдельный интерфейс, чтобы службу можно было проверять без сети.</summary>
public interface IWeatherSource
{
    Task<WeatherReading?> FetchAsync(double latitude, double longitude, CancellationToken ct);
}
