using Ag1.Domain.Providers;

namespace Ag1.Domain.Tests.Providers;

/// <summary>
/// The provider profile (design spec P5.4 contract 2; plan revision 61, design notes C1): what a
/// profile must be, the first thing wrong named; the defaults of the two waits; the origin requests are judged by.
/// </summary>
public sealed class ProviderProfileTests
{
    private static readonly ProviderProfile Remote = new("anthropic", ProviderProtocol.Anthropic, new Uri("https://api.anthropic.com"), "claude-opus-5-5", 200_000, 32_000, Effort: "high", SecretRef: "anthropic.key");

    [Fact]
    public void A_remote_and_the_local_default_profile_are_well_formed_with_their_waits_and_origins()
    {
        Assert.Null(Remote.Check());
        Assert.Null(ProviderProfile.LocalDefault.Check());
        Assert.Equal((120_000, 60_000, "https://api.anthropic.com"), (Remote.EffectivePrefillTimeoutMs, Remote.EffectiveIdleTimeoutMs, Remote.Origin));
        Assert.Equal((600_000, 60_000, "http://127.0.0.1:8080"), (ProviderProfile.LocalDefault.EffectivePrefillTimeoutMs, ProviderProfile.LocalDefault.EffectiveIdleTimeoutMs, ProviderProfile.LocalDefault.Origin));
        Assert.Equal((ProviderProtocol.OpenAiCompat, true, null), (ProviderProfile.LocalDefault.Protocol, ProviderProfile.LocalDefault.Local, ProviderProfile.LocalDefault.SecretRef));
        Assert.Equal((5_000, 7_000), ((Remote with { PrefillTimeoutMs = 5_000 }).EffectivePrefillTimeoutMs, (Remote with { IdleTimeoutMs = 7_000 }).EffectiveIdleTimeoutMs));
        Assert.Equal("https://api.example.com", (Remote with { BaseUrl = new Uri("HTTPS://API.Example.COM/v1/") }).Origin);
        Assert.Null((Remote with { BaseUrl = new Uri("https://openrouter.ai/api") }).Check());
        Assert.Null((ProviderProfile.LocalDefault with { BaseUrl = new Uri("https://localhost:8443") }).Check());
    }

    public static TheoryData<string, ProviderProfile, string> Wrong => new()
    {
        { "an empty id", Remote with { Id = string.Empty }, "its id" },
        { "an upper-case id", Remote with { Id = "Anthropic" }, "its id" },
        { "an id of 65", Remote with { Id = new string('a', 65) }, "its id" },
        { "no protocol", Remote with { Protocol = ProviderProtocol.None }, "its protocol" },
        { "an undefined field", Remote with { MaxTokensField = (MaxTokensField)9 }, "its protocol" },
        { "an undefined fallback", Remote with { RefusalFallback = (RefusalFallback)9 }, "its protocol" },
        { "a relative base", Remote with { BaseUrl = new Uri("/v1", UriKind.Relative) }, "absolute" },
        { "user information", Remote with { BaseUrl = new Uri("https://user:pw@api.anthropic.com") }, "absolute" },
        { "a query", Remote with { BaseUrl = new Uri("https://api.anthropic.com?x=1") }, "absolute" },
        { "a fragment", Remote with { BaseUrl = new Uri("https://api.anthropic.com#x") }, "absolute" },
        { "remote http", Remote with { BaseUrl = new Uri("http://api.anthropic.com") }, "https on port 443" },
        { "remote on another port", Remote with { BaseUrl = new Uri("https://api.anthropic.com:8443") }, "https on port 443" },
        { "local ftp", ProviderProfile.LocalDefault with { BaseUrl = new Uri("ftp://127.0.0.1") }, "http or https" },
        { "an empty model", Remote with { Model = string.Empty }, "its model" },
        { "a model with a space", Remote with { Model = "claude opus" }, "its model" },
        { "a model of 129", Remote with { Model = new string('m', 129) }, "its model" },
        { "a window too small", Remote with { ContextWindow = 1_023 }, "context window" },
        { "a window too large", Remote with { ContextWindow = 10_000_001 }, "context window" },
        { "no output", Remote with { MaxOutputTokens = 0 }, "output limit" },
        { "output as large as the window", Remote with { MaxOutputTokens = 200_000 }, "output limit" },
        { "an empty effort", Remote with { Effort = string.Empty }, "its effort" },
        { "an upper-case effort", Remote with { Effort = "High" }, "its effort" },
        { "an effort of 17", Remote with { Effort = new string('e', 17) }, "its effort" },
        { "an empty secret", Remote with { SecretRef = string.Empty }, "secret reference" },
        { "a secret with a slash", Remote with { SecretRef = "a/b" }, "secret reference" },
        { "a prefill under 1 s", Remote with { PrefillTimeoutMs = 999 }, "prefill wait" },
        { "a prefill over 30 min", Remote with { PrefillTimeoutMs = 1_800_001 }, "prefill wait" },
        { "an idle wait under 1 s", Remote with { IdleTimeoutMs = 999 }, "idle wait" },
        { "an idle wait over 10 min", Remote with { IdleTimeoutMs = 600_001 }, "idle wait" },
    };

    [Theory]
    [MemberData(nameof(Wrong))]
    public void A_profile_that_breaks_a_rule_is_refused_with_that_rule(string why, ProviderProfile profile, string named)
    {
        string? problem = profile.Check();

        Assert.True(problem is not null, why);
        Assert.Contains(named, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void The_limits_of_each_range_are_inside_it()
    {
        Assert.All(
            (ProviderProfile[])[
                Remote with { Id = new string('a', 64) }, Remote with { Model = new string('m', 128) }, Remote with { ContextWindow = 1_024, MaxOutputTokens = 1 },
                Remote with { ContextWindow = 10_000_000 }, Remote with { MaxOutputTokens = 199_999 }, Remote with { Effort = new string('e', 16) },
                Remote with { SecretRef = new string('s', 128) }, Remote with { PrefillTimeoutMs = 1_000 }, Remote with { PrefillTimeoutMs = 1_800_000 },
                Remote with { IdleTimeoutMs = 1_000 }, Remote with { IdleTimeoutMs = 600_000 }, Remote with { Effort = null, SecretRef = null }],
            static profile => Assert.Null(profile.Check()));
    }
}
