using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ag1.Contracts.Json;

/// <summary>
/// Writes an enumeration as the name of its member with a lower-case first letter, the spelling of IPC messages
/// (design spec §7.5), and accepts only those spellings. The unset member, value 0, is neither written nor read.
/// </summary>
internal sealed class CamelCaseEnumJsonConverter<TEnum> : JsonConverter<TEnum>
    where TEnum : struct, Enum
{
    private readonly FrozenDictionary<string, TEnum> _byName = Enum.GetValues<TEnum>()
        .Where(static value => !EqualityComparer<TEnum>.Default.Equals(value, default))
        .ToFrozenDictionary(Spell, StringComparer.Ordinal);

    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && reader.GetString() is { } name && _byName.TryGetValue(name, out TEnum value)
            ? value
            : throw new JsonException($"Expected one of the values of {typeof(TEnum).Name}.");

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
        if (!Enum.IsDefined(value) || EqualityComparer<TEnum>.Default.Equals(value, default))
        {
            throw new JsonException($"{typeof(TEnum).Name} has no member to write for this value.");
        }

        writer.WriteStringValue(Spell(value));
    }

    private static string Spell(TEnum value)
    {
        string name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
