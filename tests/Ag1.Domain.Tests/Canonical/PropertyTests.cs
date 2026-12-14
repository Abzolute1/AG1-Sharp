using Ag1.Domain.Canonical;
using Ag1.Testing.Json;
using FsCheck.Xunit;

namespace Ag1.Domain.Tests.Canonical;

/// <summary>
/// Properties of AG1-CJ1 over generated documents (AC-1.04): 1,000 cases each from a fixed seed. FsCheck prints
/// the failing <see cref="JsonCase"/>, whose seed reproduces the document.
/// </summary>
public sealed class PropertyTests
{
    private const string Replay = "(20261115,9069)";
    private const int Cases = 1_000;

    [Property(MaxTest = Cases, Replay = Replay, Arbitrary = [typeof(JsonCaseArbitrary)])]
    public void Canonicalising_is_idempotent(JsonCase c)
    {
        byte[] once = CanonicalJson.Canonicalize(JsonModelRenderer.RenderVariant(c.Model, c.Random(1), VariantOptions.All));

        Assert.Equal(once, CanonicalJson.Canonicalize(once));
        Assert.True(CanonicalJson.IsCanonical(once));
    }

    [Property(MaxTest = Cases, Replay = Replay, Arbitrary = [typeof(JsonCaseArbitrary)])]
    public void Member_order_does_not_matter(JsonCase c)
    {
        var shuffleOnly = new VariantOptions(ShuffleMembers: true, Whitespace: false, Escapes: false);

        byte[] first = CanonicalJson.Canonicalize(JsonModelRenderer.RenderVariant(c.Model, c.Random(1), shuffleOnly));
        byte[] second = CanonicalJson.Canonicalize(JsonModelRenderer.RenderVariant(c.Model, c.Random(2), shuffleOnly));

        Assert.Equal(first, second);
    }

    [Property(MaxTest = Cases, Replay = Replay, Arbitrary = [typeof(JsonCaseArbitrary)])]
    public void Whitespace_does_not_matter(JsonCase c)
    {
        var none = new VariantOptions(ShuffleMembers: false, Whitespace: false, Escapes: false);
        var whitespaceOnly = new VariantOptions(ShuffleMembers: false, Whitespace: true, Escapes: false);

        byte[] compact = CanonicalJson.Canonicalize(JsonModelRenderer.RenderVariant(c.Model, c.Random(1), none));
        byte[] spaced = CanonicalJson.Canonicalize(JsonModelRenderer.RenderVariant(c.Model, c.Random(1), whitespaceOnly));

        Assert.Equal(compact, spaced);
    }

    [Property(MaxTest = Cases, Replay = Replay, Arbitrary = [typeof(JsonCaseArbitrary)])]
    public void Escape_spelling_does_not_matter(JsonCase c)
    {
        var escapesOnly = new VariantOptions(ShuffleMembers: false, Whitespace: false, Escapes: true);

        byte[] first = CanonicalJson.Canonicalize(JsonModelRenderer.RenderVariant(c.Model, c.Random(1), escapesOnly));
        byte[] second = CanonicalJson.Canonicalize(JsonModelRenderer.RenderVariant(c.Model, c.Random(2), escapesOnly));

        Assert.Equal(first, second);
    }

    [Property(MaxTest = Cases, Replay = Replay, Arbitrary = [typeof(JsonCaseArbitrary)])]
    public void Every_spelling_canonicalises_to_the_independent_oracle(JsonCase c)
    {
        byte[] expected = JsonModelRenderer.RenderCanonical(c.Model);

        byte[] actual = CanonicalJson.Canonicalize(JsonModelRenderer.RenderVariant(c.Model, c.Random(1), VariantOptions.All));

        Assert.Equal(Convert.ToHexString(expected), Convert.ToHexString(actual));
    }

    [Property(MaxTest = Cases, Replay = Replay, Arbitrary = [typeof(JsonCaseArbitrary)])]
    public void Arbitrary_bytes_never_escape_as_anything_but_a_rejection(JsonCase c)
    {
        byte[] bytes = new byte[c.Seed % 64];
        c.Random(3).Fill(bytes);

        bool accepted = CanonicalJson.TryCanonicalize(bytes, out byte[]? canonical, out CanonicalJsonRejection rejection);

        Assert.Equal(accepted, canonical is not null);
        Assert.Equal(accepted, rejection == CanonicalJsonRejection.None);
    }
}
