using System.Security.Cryptography;
using System.Text;
using DeckPanel.Core.Models;

namespace DeckPanel.Core.Pairing;

/// <summary>
/// Сопряжение панелей по 6-значному PIN. PIN живёт ограниченное время, после успешного
/// сопряжения выдаётся долгоживущий токен; в конфиге хранится только его SHA-256.
/// </summary>
public sealed class PairingService
{
    private readonly object _lock = new();
    private readonly Func<DateTimeOffset> _clock;
    private string? _pin;
    private DateTimeOffset _pinExpires;
    private int _failedAttempts;
    private bool _locked;

    private const string LockedMessage =
        "PIN заблокирован после 3 неверных попыток. Запросите новый: в трее агента «Подключить планшет».";

    public TimeSpan PinLifetime { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Неверных попыток на один PIN; после последней PIN недействителен до выдачи нового.</summary>
    public int MaxFailedAttempts { get; init; } = 3;

    public PairingService(Func<DateTimeOffset>? clock = null) => _clock = clock ?? (() => DateTimeOffset.UtcNow);

    /// <summary>Текущий PIN или null, если он не выдан или истёк.</summary>
    public string? CurrentPin
    {
        get
        {
            lock (_lock) return _pin is not null && _clock() < _pinExpires ? _pin : null;
        }
    }

    public DateTimeOffset PinExpires { get { lock (_lock) return _pinExpires; } }

    /// <summary>Генерирует новый PIN и сбрасывает счётчик неудачных попыток.</summary>
    public string IssuePin()
    {
        lock (_lock)
        {
            _pin = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
            _pinExpires = _clock() + PinLifetime;
            _failedAttempts = 0;
            _locked = false;
            return _pin;
        }
    }

    public PairResult TryPair(AgentConfig config, string pin, string clientName, string? mac = null)
    {
        lock (_lock)
        {
            // Заблокированный PIN не принимается даже верный, пока не выдан новый
            if (_locked) return PairResult.Fail("pin_locked", LockedMessage);

            if (_pin is null || _clock() >= _pinExpires)
                return PairResult.Fail("pin_expired", "PIN не выдан или истёк. Запросите новый в трее агента.");

            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(pin ?? ""), Encoding.ASCII.GetBytes(_pin)))
            {
                if (++_failedAttempts >= MaxFailedAttempts)
                {
                    _pin = null;
                    _locked = true;
                    return PairResult.Fail("pin_locked", LockedMessage);
                }
                var left = MaxFailedAttempts - _failedAttempts;
                return PairResult.Fail("pin_invalid", $"Неверный PIN. Осталось попыток: {left}.");
            }

            var token = GenerateToken();
            var normalizedMac = NormalizeMac(mac);
            // То же устройство подключается повторно (например, после переустановки): обновляем запись, а не плодим дубликаты
            var device = normalizedMac.Length > 0 ? config.PairedDevices.FirstOrDefault(d => d.Mac == normalizedMac) : null;
            if (device is null)
            {
                device = new PairedDevice();
                config.PairedDevices.Add(device);
            }
            device.Name = string.IsNullOrWhiteSpace(clientName) ? "Панель" : clientName.Trim();
            device.TokenHash = Hash(token);
            device.Mac = normalizedMac;
            _pin = null; // одноразовый
            return PairResult.Ok(token, device);
        }
    }

    public PairedDevice? Validate(AgentConfig config, string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var hash = Hash(token);
        foreach (var d in config.PairedDevices)
        {
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(d.TokenHash), Encoding.ASCII.GetBytes(hash)))
            {
                d.LastSeen = _clock();
                return d;
            }
        }
        return null;
    }

    /// <summary>
    /// Устройство с таким MAC-адресом уже подключалось: выдаёт ему новый токен без PIN. Старый токен перестаёт действовать.
    /// Возвращает null, если такого устройства нет.
    /// </summary>
    public PairResult? RecognizeByMac(AgentConfig config, string? mac)
    {
        var normalized = NormalizeMac(mac);
        if (normalized.Length == 0) return null;
        lock (_lock)
        {
            var device = config.PairedDevices.FirstOrDefault(d => d.Mac == normalized);
            if (device is null) return null;
            var token = GenerateToken();
            device.TokenHash = Hash(token);
            device.LastSeen = _clock();
            return PairResult.Ok(token, device);
        }
    }

    /// <summary>Шесть байт в нижнем регистре без разделителей: «AA-BB-CC-DD-EE-FF» → «aabbccddeeff». Некорректное значение даёт пустую строку.</summary>
    public static string NormalizeMac(string? mac)
    {
        if (string.IsNullOrWhiteSpace(mac)) return "";
        var hex = new string(mac.Where(Uri.IsHexDigit).ToArray()).ToLowerInvariant();
        return hex.Length == 12 && hex != "000000000000" && hex != "ffffffffffff" ? hex : "";
    }

    public static string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

public sealed record PairResult(bool Success, string? Token, PairedDevice? Device, string? ErrorCode, string? ErrorMessage)
{
    public static PairResult Ok(string token, PairedDevice device) => new(true, token, device, null, null);
    public static PairResult Fail(string code, string message) => new(false, null, null, code, message);
}
