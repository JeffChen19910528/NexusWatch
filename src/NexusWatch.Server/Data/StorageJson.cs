using System.Text.Json;
using System.Text.Json.Serialization;
using NexusWatch.Contracts;
using NexusWatch.Core;

namespace NexusWatch.Server.Data;

/// <summary>The format of every JSON column. Writers and readers both go through here.</summary>
public static class StorageJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Escaped NUL characters are removed because PostgreSQL rejects them in JSON.</summary>
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options).Replace("\\u0000", "");

    public static T? Deserialize<T>(string? json) => json is null ? default : JsonSerializer.Deserialize<T>(json, Options);

    /// <summary>A stored document passed through to a response unchanged.</summary>
    public static JsonElement Raw(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    public static List<CollectorStatusDto> ReadCollectors(this MonitoringAgent agent) =>
        Deserialize<List<CollectorStatusDto>>(agent.CollectorsJson)!;
}
