using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Providers.Anthropic;
using Ag1.Providers.OpenAi;

namespace Ag1.Providers.Tests.OpenAi;

/// <summary>
/// The catalog's reasoning on the wire (provider setup of 2026-12-03): the session's level goes in exactly the member the catalog
/// names for the model, nested along its path, at the tail; a level the model does not have, the model's own default and a model the
/// catalog does not know send nothing; DeepSeek's rule, the reasoning of every earlier answer back as <c>reasoning_content</c> when
/// tools are offered, is done as data; and the Anthropic request sends no thinking and no effort for a silent model.
/// </summary>
public sealed class ReasoningWireTests
{
    private static readonly ToolDefinition Read = new("read", "Read a file.", JsonDocument.Parse("""{"type":"object","properties":{"path":{"type":"string"}}}""").RootElement.Clone());
    private static readonly ReasoningWire DeepSeek = new("reasoning_effort", ["low", "high", "max"], ReasoningReplay.ReasoningContentWithTools);
    private static readonly ProviderProfile Chat = new("deepseek-v4-pro", ProviderProtocol.OpenAiCompat, new Uri("https://api.deepseek.com"), "deepseek-v4-pro", 1_000_000, 8_192, SecretRef: "deepseek", Reasoning: DeepSeek, ChatPath: "/chat/completions");

    private static readonly ModelMessage[] History =
    [
        new UserMessage("Read a.txt."),
        new AssistantMessage([new ThinkingBlock("I should read it. "), new ThinkingBlock("Then answer."), new ToolCallBlock("call_1", "read", """{"path":"a.txt"}""")]),
        new ToolResultMessage("call_1", "one", IsError: false),
        new UserMessage("Go on."),
    ];

    [Theory]
    [InlineData(ModelEffort.Low, "low")]
    [InlineData(ModelEffort.High, "high")]
    [InlineData(ModelEffort.Max, "max")]
    public void A_level_the_model_has_goes_in_the_member_the_catalog_names(ModelEffort effort, string word)
    {
        using JsonDocument body = Body(Chat, effort, tools: true);

        Assert.Equal(word, body.RootElement.GetProperty("reasoning_effort").GetString());
        Assert.Equal("reasoning_effort", body.RootElement.EnumerateObject().Last().Name);
    }

    [Theory]
    [InlineData(ModelEffort.Medium)]
    [InlineData(ModelEffort.XHigh)]
    [InlineData(ModelEffort.None)]
    public void A_level_the_model_lacks_or_its_own_default_sends_no_reasoning_member(ModelEffort effort)
    {
        using JsonDocument body = Body(Chat, effort, tools: true);

        Assert.False(body.RootElement.TryGetProperty("reasoning_effort", out _));
    }

    [Fact]
    public void A_dotted_member_is_written_nested()
    {
        using JsonDocument body = Body(Chat with { Reasoning = new ReasoningWire("reasoning.effort", ["low", "high"]) }, ModelEffort.High, tools: false);

        Assert.Equal("high", body.RootElement.GetProperty("reasoning").GetProperty("effort").GetString());
    }

    [Fact]
    public void A_model_the_catalog_does_not_know_sends_no_reasoning_member_and_no_reasoning_back()
    {
        string text = Text(Chat with { Reasoning = ReasoningWire.Silent }, ModelEffort.High, tools: true);

        Assert.DoesNotContain("reasoning", text, StringComparison.Ordinal);
    }

    [Fact]
    public void With_tools_each_earlier_answer_carries_its_reasoning_back_and_without_them_none_does()
    {
        using JsonDocument withTools = Body(Chat, ModelEffort.High, tools: true);
        using JsonDocument without = Body(Chat, ModelEffort.High, tools: false);
        using JsonDocument noRule = Body(Chat with { Reasoning = DeepSeek with { Replay = ReasoningReplay.None } }, ModelEffort.High, tools: true);

        JsonElement answer = withTools.RootElement.GetProperty("messages")[2];
        Assert.Equal("assistant", answer.GetProperty("role").GetString());
        Assert.Equal("I should read it. Then answer.", answer.GetProperty("reasoning_content").GetString());
        Assert.False(without.RootElement.GetProperty("messages")[2].TryGetProperty("reasoning_content", out _));
        Assert.False(noRule.RootElement.GetProperty("messages")[2].TryGetProperty("reasoning_content", out _));
    }

    [Fact]
    public void With_reasoning_carried_back_one_request_is_still_a_prefix_of_the_next_without_its_tail()
    {
        var first = new ModelRequest("sys", History[..1], [Read], 4_096, ModelEffort.High);
        var second = new ModelRequest("sys", History, [Read], 4_096, ModelEffort.High);

        string one = Head(OpenAiRequest.Body(first, Chat));
        string two = Head(OpenAiRequest.Body(second, Chat));

        Assert.StartsWith(one, two, StringComparison.Ordinal);
    }

    [Fact]
    public void The_chat_path_of_the_profile_is_used_under_its_base_url()
    {
        EgressRequest request = OpenAiRequest.Build(new ModelRequest("sys", [new UserMessage("hi")], [], 100, ModelEffort.None), Chat);
        EgressRequest local = OpenAiRequest.Build(new ModelRequest("sys", [new UserMessage("hi")], [], 100, ModelEffort.None), ProviderProfile.LocalDefault);

        Assert.Equal("https://api.deepseek.com/chat/completions", request.Uri.AbsoluteUri);
        Assert.Equal("http://127.0.0.1:8080/v1/chat/completions", local.Uri.AbsoluteUri);
    }

    [Fact]
    public void An_anthropic_model_the_catalog_does_not_know_is_sent_no_thinking_and_no_effort()
    {
        ProviderProfile silent = ProviderProfile.AnthropicDefault with { Model = "claude-unknown", Reasoning = ReasoningWire.Silent };

        using JsonDocument body = JsonDocument.Parse(AnthropicRequest.Body(new ModelRequest("sys", [new UserMessage("hi")], [], 100, ModelEffort.High), silent));

        Assert.False(body.RootElement.TryGetProperty("thinking", out _));
        Assert.False(body.RootElement.TryGetProperty("output_config", out _));
    }

    [Theory]
    [InlineData(ModelEffort.XHigh, "xhigh")]
    [InlineData(ModelEffort.Max, "max")]
    public void An_anthropic_model_of_the_catalog_is_sent_its_level_in_output_config(ModelEffort effort, string word)
    {
        ProviderProfile wired = ProviderProfile.AnthropicDefault with { Reasoning = new ReasoningWire("output_config.effort", ["low", "medium", "high", "xhigh", "max"]) };

        using JsonDocument body = JsonDocument.Parse(AnthropicRequest.Body(new ModelRequest("sys", [new UserMessage("hi")], [], 100, effort), wired));

        Assert.Equal(word, body.RootElement.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal("adaptive", body.RootElement.GetProperty("thinking").GetProperty("type").GetString());
    }

    [Fact]
    public void An_anthropic_level_the_model_lacks_is_not_sent()
    {
        ProviderProfile wired = ProviderProfile.AnthropicDefault with { Reasoning = new ReasoningWire("output_config.effort", ["low", "medium", "high", "max"]) };

        using JsonDocument body = JsonDocument.Parse(AnthropicRequest.Body(new ModelRequest("sys", [new UserMessage("hi")], [], 100, ModelEffort.XHigh), wired));

        Assert.False(body.RootElement.TryGetProperty("output_config", out _));
    }

    private static string Text(ProviderProfile profile, ModelEffort effort, bool tools) =>
        System.Text.Encoding.UTF8.GetString(OpenAiRequest.Body(new ModelRequest("sys", History, tools ? [Read] : [], 4_096, effort), profile));

    [Theory]
    [InlineData(ModelEffort.Off, "off")]
    [InlineData(ModelEffort.Low, "low")]
    [InlineData(ModelEffort.XHigh, "xhigh")]
    public void A_model_whose_word_for_no_reasoning_is_off_gets_off_for_none_and_every_other_level_as_it_is(ModelEffort effort, string word)
    {
        var qwen4 = new ReasoningWire("reasoning_effort", ["none", "low", "high", "xhigh"], OffWord: "off");

        using JsonDocument body = Body(Chat with { Reasoning = qwen4 }, effort, tools: false);

        Assert.Equal(word, body.RootElement.GetProperty("reasoning_effort").GetString());
        Assert.Null(qwen4.Check());
        Assert.NotNull((qwen4 with { OffWord = "Off!" }).Check());
        Assert.NotEqual(qwen4, qwen4 with { OffWord = null });
    }

    private static JsonDocument Body(ProviderProfile profile, ModelEffort effort, bool tools) => JsonDocument.Parse(Text(profile, effort, tools));

    /// <summary>The body up to its tail: the model, the tools and the messages, without the end of the list.</summary>
    private static string Head(byte[] body)
    {
        string text = System.Text.Encoding.UTF8.GetString(body);
        return text[..text.IndexOf("],\"stream\":", StringComparison.Ordinal)];
    }
}
