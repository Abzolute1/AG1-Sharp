using System.Text.Json;
using System.Text.Json.Serialization;
using Ag1.Domain.Authority;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Json;

/// <summary>Writes a policy revision as the text form of its digest.</summary>
internal sealed class PolicyRevisionJsonConverter : JsonConverter<PolicyRevision>
{
    public override PolicyRevision Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && Sha256Digest.TryParse(reader.GetString(), out Sha256Digest digest)
            ? new PolicyRevision(digest)
            : throw new JsonException("Expected a policy revision of the form 'sha256:<64 lowercase hex>'.");

    public override void Write(Utf8JsonWriter writer, PolicyRevision value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
