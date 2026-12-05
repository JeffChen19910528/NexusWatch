using System.Text.Json;
using System.Text.Json.Serialization;

namespace NexusWatch.Server.Data;

/// <summary>PostgreSQL cannot store NUL, so it is removed from every string while a request body is read.</summary>
public sealed class NulStrippingStringConverter : JsonConverter<string>
{
    private static string Clean(string value) => value.Contains('\0') ? value.Replace("\0", "") : value;

    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetString() is { } value ? Clean(value) : null;

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);

    public override string ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Clean(reader.GetString()!);

    public override void WriteAsPropertyName(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WritePropertyName(value);
}
