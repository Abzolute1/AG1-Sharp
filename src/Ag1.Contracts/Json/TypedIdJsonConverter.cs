using System.Text.Json;
using System.Text.Json.Serialization;
using Ag1.Domain.Ids;

namespace Ag1.Contracts.Json;

/// <summary>Writes an identifier as its text form and accepts nothing else.</summary>
internal sealed class TypedIdJsonConverter<T> : JsonConverter<T>
    where T : struct, ITypedId<T>
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && TypedId.TryParse(reader.GetString(), out T id)
            ? id
            : throw new JsonException($"Expected an identifier of the form '{T.Prefix}_<32 hex>'.");

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(TypedId.Format(value));
}
