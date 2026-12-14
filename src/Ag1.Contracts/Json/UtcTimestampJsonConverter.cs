using System.Text.Json;
using System.Text.Json.Serialization;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Json;

/// <summary>Writes an instant in the one timestamp form, <c>yyyy-MM-ddTHH:mm:ss.fffffffZ</c>, and accepts nothing else.</summary>
internal sealed class UtcTimestampJsonConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && UtcTimestamp.TryParse(reader.GetString(), out DateTimeOffset instant)
            ? instant
            : throw new JsonException("Expected a UTC timestamp of the form yyyy-MM-ddTHH:mm:ss.fffffffZ.");

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(UtcTimestamp.ToText(value));
}
