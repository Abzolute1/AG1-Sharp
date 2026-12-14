using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tests.Primitives;

public sealed class Sha256DigestTests
{
    private const string AbcDigest = "sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    [Fact]
    public void Compute_matches_the_published_test_vector()
    {
        Assert.Equal(AbcDigest, Sha256Digest.Compute(Encoding.ASCII.GetBytes("abc")).ToString());
        Assert.Equal(
            "sha256:e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            Sha256Digest.Compute([]).ToString());
    }

    [Fact]
    public void Text_and_bytes_round_trip()
    {
        Sha256Digest digest = Sha256Digest.Parse(AbcDigest);

        Assert.Equal(AbcDigest, digest.ToString());
        Assert.Equal(Sha256Digest.TextLength, digest.ToString().Length);
        Assert.Equal(digest, new Sha256Digest(digest.ToArray()));
        Assert.Equal(0xba, digest.ToArray()[0]);
        Assert.Equal(0xad, digest.ToArray()[31]);
    }

    [Fact]
    public void Zero_is_the_default_and_thirty_two_zero_bytes()
    {
        Assert.True(Sha256Digest.Zero.IsZero);
        Assert.Equal(default, Sha256Digest.Zero);
        Assert.Equal(new byte[32], Sha256Digest.Zero.ToArray());
        Assert.False(Sha256Digest.Parse(AbcDigest).IsZero);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    [InlineData("sha256:BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")]
    [InlineData("SHA256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    [InlineData("sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015a")]
    [InlineData("sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015adf")]
    [InlineData("sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ag")]
    [InlineData("sha512:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    public void Malformed_text_is_rejected(string text)
    {
        Assert.False(Sha256Digest.TryParse(text, out _));
        MalformedValueException error = Assert.Throws<MalformedValueException>(() => Sha256Digest.Parse(text));
        Assert.Equal(ErrorCodes.DigestMalformed, error.Code);
    }

    [Fact]
    public void Null_text_is_rejected() => Assert.False(Sha256Digest.TryParse(null, out _));

    [Fact]
    public void Wrong_byte_counts_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new Sha256Digest(new byte[31]));
        Assert.Throws<ArgumentException>(() => new Sha256Digest(new byte[33]));
        Assert.Throws<ArgumentException>(() => Sha256Digest.Zero.CopyTo(new byte[31]));
    }

    [Fact]
    public void Equality_is_by_value()
    {
        Sha256Digest a = Sha256Digest.Compute("x"u8);
        Sha256Digest b = Sha256Digest.Compute("x"u8);
        Sha256Digest c = Sha256Digest.Compute("y"u8);

        Assert.Equal(a, b);
        Assert.True(a == b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, c);
        Assert.True(a != c);
    }
}
