using System.Text.Json;
using System.Text.Json.Serialization;
using DeckPanel.Core.Weather;

namespace DeckPanel.Core.Models;

public static class PanelSettingsValidation
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static WeatherConfig ReadWeather(JsonElement value)
    {
        var cfg = value.Deserialize<WeatherConfig>(Options) ?? throw new ArgumentException("Нужны настройки погоды");
        if (cfg.City is null || cfg.City.Trim().Length is < 1 or > 80 ||
            !double.IsFinite(cfg.Latitude) || cfg.Latitude is < -90 or > 90 ||
            !double.IsFinite(cfg.Longitude) || cfg.Longitude is < -180 or > 180 ||
            cfg.RefreshMinutes is < 5 or > 180 || cfg.Provider is not ("auto" or "rp5" or "open-meteo"))
            throw new ArgumentException("Проверьте город, координаты, источник и интервал 5–180 минут");
        if (!Uri.TryCreate(cfg.Rp5Url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !(uri.Host.Equals("rp5.ru", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".rp5.ru", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Адрес прогноза должен быть HTTPS-страницей RP5");
        cfg.City = cfg.City.Trim(); return cfg;
    }
    public static AppearanceConfig ReadAppearance(JsonElement value) => AppearanceConfig.Validate(value.Deserialize<AppearanceConfig>(Options) ?? throw new ArgumentException("Нужны настройки вида"));
    public static AlertsConfig ReadAlerts(JsonElement value) => value.Deserialize<AlertsConfig>(Options) ?? throw new ArgumentException("Нужны настройки предупреждений");
    public static ScreensaverConfig ReadScreensaver(JsonElement value) => value.Deserialize<ScreensaverConfig>(Options) ?? throw new ArgumentException("Нужны настройки заставки");
    public static Network.InternetConfig ReadInternet(JsonElement value)
    {
        var config=value.Deserialize<Network.InternetConfig>(Options) ?? throw new ArgumentException("Нужны настройки интернета");
        config.ProviderHost=config.ProviderHost?.Trim() ?? "";
        if(config.ProviderHost.Length is <1 or >253 || Uri.CheckHostName(config.ProviderHost)==UriHostNameType.Unknown ||
            config.ProviderHost.Any(c=>!(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or ':')))
            throw new ArgumentException("Укажите IP-адрес или домен провайдера без порта и ссылки");
        return config;
    }
}
