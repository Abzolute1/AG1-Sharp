using Ag1.Testing;
using Ag1.Testing.Json;

namespace Ag1.Domain.Tests.Canonical;

/// <summary>One generated JSON document, identified by the seed that produced it so a failure can be replayed.</summary>
public sealed record JsonCase(int Seed)
{
    public JsonModel Model => JsonModelGenerator.Generate(new SeededRandomSource((ulong)Seed));

    /// <summary>An independent random stream for rendering variant <paramref name="variant"/> of this case.</summary>
    public SeededRandomSource Random(int variant) => new(((ulong)Seed * 1_000_003UL) + (ulong)variant);
}
