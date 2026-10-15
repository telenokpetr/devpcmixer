using System.Net;

namespace DeckPanel.Core.Security;

/// <summary>
/// Защита WebSocket и HTTP агента от запросов, которые браузер отправляет по указанию постороннего сайта.
///
/// Браузер разрешает любой странице открыть WebSocket на localhost или на адрес в локальной сети.
/// Без проверок такая страница получает доступ к агенту с теми же правами, что и панель на самом ПК.
/// Две проверки это закрывают:
///  - <see cref="IsOriginAllowed"/>: заголовок Origin должен указывать на тот же адрес, что и Host. Страница чужого сайта
///    всегда присылает свой Origin, поэтому не проходит. Клиенты без браузера (скрипты, нативные приложения) Origin не шлют.
///  - <see cref="IsHostAllowed"/>: заголовок Host должен быть адресом-литералом, localhost или именем этого ПК. Это закрывает
///    DNS rebinding, когда чужое доменное имя на время указывает на локальный адрес.
/// </summary>
public static class RequestGuard
{
    public static bool IsHostAllowed(string? hostHeader, string machineName, IEnumerable<string>? extraHosts = null)
    {
        if (!TryParseHost(hostHeader, out var host, out _)) return false;

        if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal)) return true;
        if (IPAddress.TryParse(host, out _)) return true; // адрес-литерал: доменное имя подменить нельзя

        var machine = (machineName ?? "").Trim().ToLowerInvariant();
        if (machine.Length > 0 && (host == machine || host == machine + ".local")) return true;

        if (extraHosts is not null)
        {
            foreach (var extra in extraHosts)
                if (!string.IsNullOrWhiteSpace(extra) && string.Equals(host, extra.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
        }
        return false;
    }

    /// <summary>
    /// true, если Origin отсутствует (клиент не браузер) или совпадает с Host по имени и порту.
    /// Значение "null", другие схемы (file, chrome-extension) и несовпадение дают false.
    /// </summary>
    public static bool IsOriginAllowed(string? originHeader, string? hostHeader)
    {
        if (string.IsNullOrWhiteSpace(originHeader)) return true;
        if (!Uri.TryCreate(originHeader.Trim(), UriKind.Absolute, out var origin)) return false;
        if (origin.Scheme is not ("http" or "https")) return false;
        if (!TryParseHost(hostHeader, out var host, out var hostPort)) return false;

        var originHost = origin.IdnHost.Trim('[', ']').ToLowerInvariant();
        var originPort = origin.Port; // Uri подставляет 80 и 443 для схемы
        var expectedPort = hostPort ?? (origin.Scheme == "https" ? 443 : 80);

        return originHost == host && originPort == expectedPort;
    }

    /// <summary>Разбирает заголовок Host: имя или адрес с необязательным портом, IPv6 в квадратных скобках.</summary>
    internal static bool TryParseHost(string? header, out string host, out int? port)
    {
        host = "";
        port = null;
        if (string.IsNullOrWhiteSpace(header)) return false;
        var h = header.Trim();

        string portText = "";
        if (h.StartsWith('['))
        {
            var end = h.IndexOf(']');
            if (end < 2) return false;
            host = h[1..end].ToLowerInvariant();
            var rest = h[(end + 1)..];
            if (rest.Length > 0)
            {
                if (!rest.StartsWith(':')) return false;
                portText = rest[1..];
            }
        }
        else
        {
            var colon = h.IndexOf(':');
            if (colon >= 0)
            {
                if (h.IndexOf(':', colon + 1) >= 0) return false; // IPv6 без скобок в Host недопустим
                host = h[..colon].ToLowerInvariant();
                portText = h[(colon + 1)..];
            }
            else host = h.ToLowerInvariant();
        }

        if (host.Length == 0 || host.Any(c => char.IsWhiteSpace(c) || c is '/' or '\\' or '@' or '?' or '#')) return false;
        if (portText.Length > 0)
        {
            if (!int.TryParse(portText, out var p) || p is < 1 or > 65535) return false;
            port = p;
        }
        return true;
    }
}

/// <summary>Параметры безопасности агента.</summary>
public sealed class SecurityConfig
{
    /// <summary>Доверять панели на самом ПК без сопряжения. Выключается автоматически, если агент запущен от администратора.</summary>
    public bool TrustLocalhost { get; set; } = true;

    /// <summary>Дополнительные имена хостов, по которым панель открывают в сети (например, DNS-имя в домашней сети).</summary>
    public List<string> AllowedHosts { get; set; } = new();

    /// <summary>
    /// Узнавать ранее подключённое устройство по MAC-адресу без PIN (после очистки данных приложения или переустановки).
    /// Работает только внутри той же локальной сети. MAC-адрес можно подделать, поэтому для строгой защиты выключите.
    /// </summary>
    public bool TrustKnownMac { get; set; } = true;
}

public static class AuthPolicy
{
    /// <summary>
    /// Можно ли пустить соединение без сопряжения. Только для петли и только если агент не повышен: иначе любой
    /// локальный процесс с обычными правами получил бы управление агентом с правами администратора.
    /// </summary>
    public static bool IsLocalTrusted(IPAddress? remote, bool agentIsElevated, SecurityConfig config)
    {
        if (!config.TrustLocalhost || agentIsElevated || remote is null) return false;
        if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
        return IPAddress.IsLoopback(remote);
    }
}

/// <summary>Какие действия можно запускать напрямую по команде из сети. Остальные только из настроенных слотов.</summary>
public static class ActionPolicy
{
    // Всё, что запускает программы, нажимает клавиши или управляет питанием, нельзя исполнять по произвольному запросу.
    private static readonly string[] SafePrefixes = { "audio.", "navigation.", "media.", "obs.", "metric.", "widget." };

    /// <summary>Приводит тип действия к каноническому виду так же, как это делает ActionsService.</summary>
    public static string Normalize(string actionType)
    {
        var t = (actionType ?? "").Trim().Replace(':', '.').ToLowerInvariant();
        if (t.StartsWith("builtin.", StringComparison.Ordinal)) t = t["builtin.".Length..];
        return t;
    }

    public static bool IsSafeForDirectRun(string actionType)
    {
        var t = Normalize(actionType);
        return SafePrefixes.Any(p => t.StartsWith(p, StringComparison.Ordinal)) || IsParameterless(t);
    }

    // Действия Discord при недоступном IPC нажимают сочетание клавиш из параметра. Напрямую их можно вызывать,
    // но параметры клиента отбрасываются и используется сочетание по умолчанию.
    private static bool IsParameterless(string normalizedType) => normalizedType.StartsWith("discord.", StringComparison.Ordinal);

    /// <summary>
    /// Готовит прямой запуск: возвращает false для запрещённых действий, иначе канонический тип и параметры,
    /// которые разрешено передать обработчику.
    /// </summary>
    public static bool TryPrepareDirectRun(
        string actionType,
        IReadOnlyDictionary<string, string> parameters,
        out string normalizedType,
        out IReadOnlyDictionary<string, string> safeParameters)
    {
        normalizedType = Normalize(actionType);
        safeParameters = parameters;
        if (!IsSafeForDirectRun(normalizedType)) return false;
        if (IsParameterless(normalizedType)) safeParameters = new Dictionary<string, string>();
        return true;
    }
}

public static class UrlPolicy
{
    /// <summary>
    /// Адрес OBS WebSocket: схема ws или wss, узел это localhost, имя без точек (имя ПК в сети) или частный IP.
    /// Публичные адреса запрещены: иначе сторонний клиент мог бы заставить агента подключиться к чужому серверу.
    /// </summary>
    public static bool IsAllowedObsUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 200) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is not ("ws" or "wss")) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;

        var host = uri.IdnHost;
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (IPAddress.TryParse(host.Trim('[', ']'), out var ip)) return IsPrivate(ip);
        return !host.Contains('.') || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (ip.GetAddressBytes()[0] & 0xFE) == 0xFC; // fc00::/7
        var b = ip.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254);
    }
}
