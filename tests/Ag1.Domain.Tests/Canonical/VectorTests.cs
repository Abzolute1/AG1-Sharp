using System.Text.Json;
using Ag1.Domain.Canonical;
using Ag1.Testing;

namespace Ag1.Domain.Tests.Canonical;

public sealed class VectorTests
{
    private static readonly Dictionary<string, Vector> Vectors = Load();

    public static TheoryData<string> Names => [.. Vectors.Keys];

    [Fact]
    public void The_fixture_holds_at_least_forty_vectors_of_both_kinds()
    {
        Assert.True(Vectors.Count >= 40, $"only {Vectors.Count} vectors");
        Assert.Contains(Vectors.Values, static v => v.Canonical is not null);
        foreach (CanonicalJsonRejection rejection in Enum.GetValues<CanonicalJsonRejection>())
        {
            // Inputs over 1 MiB are covered by Canonical.RuleTests rather than by a megabyte of base64.
            if (rejection is not (CanonicalJsonRejection.None or CanonicalJsonRejection.TooLarge))
            {
                Assert.Contains(Vectors.Values, v => v.Rejection == rejection);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Vector_yields_the_expected_bytes_or_rejection(string name)
    {
        Vector vector = Vectors[name];

        bool accepted = CanonicalJson.TryCanonicalize(vector.Input, out byte[]? canonical, out CanonicalJsonRejection rejection);

        if (vector.Canonical is null)
        {
            Assert.False(accepted);
            Assert.Null(canonical);
            Assert.Equal(vector.Rejection, rejection);
            CanonicalJsonException error = Assert.Throws<CanonicalJsonException>(() => CanonicalJson.Canonicalize(vector.Input));
            Assert.Equal(vector.Rejection, error.Rejection);
            Assert.False(CanonicalJson.IsCanonical(vector.Input));
        }
        else
        {
            Assert.True(accepted, $"rejected as {rejection}");
            Assert.Equal(CanonicalJsonRejection.None, rejection);
            Assert.Equal(Convert.ToHexString(vector.Canonical), Convert.ToHexString(canonical!));
            Assert.Equal(vector.Input.AsSpan().SequenceEqual(vector.Canonical), CanonicalJson.IsCanonical(vector.Input));
            Assert.True(CanonicalJson.IsCanonical(canonical));
        }
    }

    private static Dictionary<string, Vector> Load()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(RepositoryPaths.Fixture("canonical-json", "vectors.json")));
        var vectors = new Dictionary<string, Vector>(StringComparer.Ordinal);
        foreach (JsonElement element in document.RootElement.GetProperty("vectors").EnumerateArray())
        {
            string name = element.GetProperty("name").GetString()!;
            byte[] input = element.GetProperty("input").GetBytesFromBase64();
            byte[]? canonical = element.TryGetProperty("canonical", out JsonElement c) ? c.GetBytesFromBase64() : null;
            CanonicalJsonRejection rejection = element.TryGetProperty("rejection", out JsonElement r)
                ? Enum.Parse<CanonicalJsonRejection>(r.GetString()!)
                : CanonicalJsonRejection.None;
            vectors.Add(name, new Vector(input, canonical, rejection));
        }

        return vectors;
    }

    private sealed record Vector(byte[] Input, byte[]? Canonical, CanonicalJsonRejection Rejection);
}
