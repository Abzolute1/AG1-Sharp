using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ag1.Contracts.Json;

/// <summary>
/// Writes an enumeration as the exact name of its member and accepts only those names. Numbers, other casings
/// and undefined values are rejected, so a stored enumeration has one spelling.
/// </summary>
internal sealed class EnumNameJsonConverter<TEnum> : JsonConverter<TEnum>
    where TEnum : struct, Enum
{
    private readonly FrozenDictionary<string, TEnum> _byName =
        Enum.GetValues<TEnum>().ToFrozenDictionary(static value => value.ToString(), StringComparer.Ordinal);

    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && reader.GetString() is { } name && _byName.TryGetValue(name, out TEnum value)
            ? value
            : throw new JsonException($"Expected one of the names of {typeof(TEnum).Name}.");

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
        if (!Enum.IsDefined(value))
        {
            throw new JsonException($"{typeof(TEnum).Name} has no member with this value.");
        }

        writer.WriteStringValue(value.ToString());
    }
}
