using System.Text.Json;
using System.Text.Json.Serialization;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Json;

/// <summary>Writes a digest as <c>sha256:&lt;64 hex&gt;</c> and accepts nothing else.</summary>
internal sealed class Sha256DigestJsonConverter : JsonConverter<Sha256Digest>
{
    public override Sha256Digest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && Sha256Digest.TryParse(reader.GetString(), out Sha256Digest digest)
            ? digest
            : throw new JsonException("Expected a digest of the form 'sha256:<64 lowercase hex>'.");

    public override void Write(Utf8JsonWriter writer, Sha256Digest value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
