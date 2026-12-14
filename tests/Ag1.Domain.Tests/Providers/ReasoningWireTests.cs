using Ag1.Domain.Providers;

namespace Ag1.Domain.Tests.Providers;

/// <summary>
/// A profile's reasoning wire and chat path (provider setup of 2026-12-03): what they may be, the first thing wrong named; two wires of
/// the same words are equal, so that a profile made again from the same catalog is the same profile.
/// </summary>
public sealed class ReasoningWireTests
{
    private static readonly ProviderProfile Chat = new("deepseek-v4-pro", ProviderProtocol.OpenAiCompat, new Uri("https://api.deepseek.com"), "deepseek-v4-pro", 1_000_000, 8_192, SecretRef: "deepseek");

    [Fact]
    public void A_wire_of_the_catalog_and_the_silent_one_are_well_formed_and_equal_by_their_words()
    {
        var one = new ReasoningWire("reasoning_effort", ["low", "high"], ReasoningReplay.ReasoningContentWithTools);
        var other = new ReasoningWire("reasoning_effort", ["low", "high"], ReasoningReplay.ReasoningContentWithTools);

        Assert.Null(one.Check());
        Assert.Null(ReasoningWire.Silent.Check());
        Assert.Null(new ReasoningWire("output_config.effort", ["xhigh"]).Check());

        // Gemini's members are camelCase (native adapters of 2026-12-03); a level stays a lower-case word.
        Assert.Null(new ReasoningWire("generationConfig.thinkingConfig.thinkingLevel", ["minimal"]).Check());
        Assert.Equal(one, other);
        Assert.Equal(one.GetHashCode(), other.GetHashCode());
        Assert.Equal(Chat with { Reasoning = one }, Chat with { Reasoning = other });
        Assert.NotEqual(one, one with { Levels = ["low"] });
        Assert.True(one.Sends("high"));
        Assert.False(one.Sends("medium"));
        Assert.False(ReasoningWire.Silent.Sends("high"));
    }

    [Theory]
    [InlineData("reasoning effort", "low")]
    [InlineData("reasoning.effort2", "low")]
    [InlineData("reasoning..effort", "low")]
    [InlineData("reasoning-effort", "low")]
    [InlineData("reasoning_effort", "Low")]
    [InlineData("reasoning_effort", "")]
    public void A_member_or_level_that_is_not_one_is_named(string path, string level) =>
        Assert.Contains("reasoning", new ReasoningWire(path, [level]).Check(), StringComparison.Ordinal);

    [Fact]
    public void Two_levels_of_one_word_are_refused() =>
        Assert.NotNull(new ReasoningWire("reasoning_effort", ["low", "low"]).Check());

    [Theory]
    [InlineData("/chat/completions", true)]
    [InlineData("/api/v1/chat/completions", true)]
    [InlineData("chat/completions", false)]
    [InlineData("/chat//completions", false)]
    [InlineData("/Chat", false)]
    [InlineData("/chat?x=1", false)]
    public void A_chat_path_begins_with_a_slash_and_has_only_path_characters(string path, bool fine)
    {
        string? problem = (Chat with { ChatPath = path }).Check();

        Assert.Equal(fine, problem is null);
        Assert.True(fine || problem!.Contains("chat path", StringComparison.Ordinal));
    }

    [Fact]
    public void A_profile_s_reasoning_is_checked_with_it() =>
        Assert.Contains("reasoning", (Chat with { Reasoning = new ReasoningWire("effort-level", ["low"]) }).Check(), StringComparison.Ordinal);
}
