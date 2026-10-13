using System.Text.Json;
using System.Text.Json.Serialization;
using DeckPanel.Core.Metrics;
using DeckPanel.Core.Models;

namespace DeckPanel.Core.Protocol;

/// <summary>
/// Сообщения протокола панель ↔ агент. Все сообщения — JSON-объекты с полем "type".
/// Описание: protocol/PROTOCOL.md в корне репозитория.
/// </summary>
public static class MessageTypes
{
    // панель → агент
    public const string Hello = "hello";
    public const string Pair = "pair";
    public const string Ping = "ping";
    public const string GetSnapshot = "get_snapshot";
    public const string SetPage = "set_page";
    public const string SetProfile = "set_profile";
    public const string Subscribe = "subscribe";
    public const string Unsubscribe = "unsubscribe";

    // агент → панель
    public const string Welcome = "welcome";
    public const string Paired = "paired";
    public const string Pong = "pong";
    public const string Snapshot = "snapshot";
    public const string State = "state";
    public const string MetricsInfo = "metrics_info";
    public const string Metrics = "metrics";
    public const string Error = "error";
}

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string Serialize<T>(T message) => JsonSerializer.Serialize(message, Options);
}

public sealed record AgentInfo(string Name, string Version, int Port);

/// <summary>Ответ на hello. Если paired = false, панели нужно пройти pair.</summary>
public sealed record WelcomeMessage(AgentInfo Agent, bool Paired, string? DeviceId)
{
    public string Type => MessageTypes.Welcome;
}

public sealed record PairedMessage(string Token, string DeviceId)
{
    public string Type => MessageTypes.Paired;
}

public sealed record PongMessage(long T)
{
    public string Type => MessageTypes.Pong;
}

public sealed record SnapshotMessage(
    AgentInfo Agent,
    IReadOnlyList<Profile> Profiles,
    IReadOnlyList<ChannelInfo> Channels,
    string ActiveProfileId,
    string ActivePageId)
{
    public string Type => MessageTypes.Snapshot;
}

public sealed record StateMessage(string ActiveProfileId, string ActivePageId)
{
    public string Type => MessageTypes.State;
}

public sealed record ErrorMessage(string Code, string Message, string? ReplyTo = null)
{
    public string Type => MessageTypes.Error;
}

/// <summary>Имена потоков для subscribe и unsubscribe.</summary>
public static class Streams
{
    public const string Metrics = "metrics";
}

/// <summary>Сведения об оборудовании и каталог метрик. Шлётся при подписке на поток metrics.</summary>
public sealed record MetricsInfoMessage(HardwareInfo Hardware, IReadOnlyList<MetricDef> Catalog, IReadOnlyList<string> Warnings)
{
    public string Type => MessageTypes.MetricsInfo;
}

/// <summary>Замер метрик. Значение null или отсутствие ключа означает, что датчик недоступен.</summary>
public sealed record MetricsMessage(long T, IReadOnlyDictionary<string, double?> V, IReadOnlyList<double> Cores)
{
    public string Type => MessageTypes.Metrics;
}
