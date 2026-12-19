using Ag1.Domain.Secrets;

namespace Ag1.Domain.Tests.Secrets;

/// <summary>
/// Secrets and redaction (design spec P5.3, P5.4 contract 3; plan revision 61, design notes C2): a
/// secret shows nothing of itself and is read only inside a callback; the redactor removes every value it was told of,
/// longest first, and the shapes of known keys that nobody told it of, and lets out nothing it cannot finish checking.
/// </summary>
public sealed class RedactorTests
{
    [Fact]
    public void A_secret_shows_nothing_of_itself_and_is_read_only_inside_its_callback_until_it_is_cleared()
    {
        var secret = new SecretValue("canary-value-0001");

        Assert.Equal("[secret]", secret.ToString());
        Assert.Equal("[secret]", $"{secret}");
        Assert.Equal(17, secret.Length);
        Assert.Equal("canary-value-0001", secret.Use(static span => new string(span)));
        Assert.DoesNotContain(typeof(SecretValue).GetProperties(), static property => property.PropertyType == typeof(string));
        Assert.True(typeof(SecretValue).IsDefined(typeof(SecretAttribute), inherit: false));

        secret.Dispose();
        Assert.Throws<ObjectDisposedException>(() => secret.Use(static span => span.Length));
    }

    [Fact]
    public void Every_value_told_is_removed_longest_first_and_one_too_short_is_not_taken()
    {
        var redactor = new Redactor();
        using var shorter = new SecretValue("abcdefgh");
        using var longer = new SecretValue("abcdefgh-ijkl");
        using var tiny = new SecretValue("abc1234");

        Assert.True(redactor.Tell(shorter));
        Assert.True(redactor.Tell(longer));
        Assert.True(redactor.Tell(longer));
        Assert.False(redactor.Tell(tiny));

        // The longer value goes first, so no tail of it is left beside the shorter one's mark.
        Assert.Equal("key [redacted] and [redacted]; abc1234 stays", redactor.Redact("key abcdefgh-ijkl and abcdefgh; abc1234 stays"));
        Assert.Equal(string.Empty, redactor.Redact(null));
        Assert.Equal("nothing secret", redactor.Redact("nothing secret"));
    }

    [Theory]
    [InlineData("failed with sk-ant-api03-AbCdEfGh_ij-KLmnop", "failed with [redacted]")]
    [InlineData("a short one sk-ant-ABCDEFGH here", "a short one [redacted] here")]
    [InlineData("key sk-proj-ABCDEFGHIJKLMNOPQRST in a message", "key [redacted] in a message")]
    [InlineData("Authorization: Bearer abc.DEF-123_xyz", "Authorization: [redacted]")]
    [InlineData("authorization: bearer abcdefghij", "authorization: [redacted]")]
    [InlineData("x-api-key: anything-at-all\nnext line", "[redacted]\nnext line")]
    [InlineData("X-Api-Key=whatever", "[redacted]")]
    [InlineData("repo ghp_0123456789abcdefghijklmnop", "repo [redacted]")]
    [InlineData("key github_pat_1234567890_abcefghij", "key [redacted]")]
    [InlineData("sk-short and bearer tiny", "sk-short and bearer tiny")]
    public void The_shapes_of_known_keys_are_removed_whoever_told_of_them(string text, string expected)
    {
        Assert.Equal(expected, new Redactor().Redact(text));
    }

    [Fact]
    public void The_shared_redactor_is_one_and_the_same()
    {
        Assert.Same(Redactor.Shared, Redactor.Shared);
    }
}
