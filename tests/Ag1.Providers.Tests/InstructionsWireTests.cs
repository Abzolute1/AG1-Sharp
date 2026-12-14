using System.Text;
using System.Text.Json.Nodes;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Providers.Anthropic;
using Ag1.Providers.Gemini;
using Ag1.Providers.OpenAi;
using Ag1.Providers.OpenAiResponses;

namespace Ag1.Providers.Tests;

/// <summary>
/// Project instructions on each wire (2026-12-10). Chat Completions and Responses send one system or developer message, the system
/// prompt then a blank line then the instructions, since many local chat templates take one system message and only first. Anthropic
/// sends the system prompt and the instructions as two text blocks, Gemini as two parts of its system instruction. Every wire sends,
/// without instructions, the bytes it sent before them; and with them, the fixed system prompt first, the same in every workspace.
/// </summary>
public sealed class InstructionsWireTests
{
    private const string System = "You are a careful agent.";
    private const string Instructions = "<project-instructions>\nUse pnpm.\n</project-instructions>";

    private static readonly ProviderProfile Responses = new(
        "openai", ProviderProtocol.OpenAiResponses, new Uri("https://api.openai.com/v1"), "gpt-6.2-astra", 400_000, 128_000, SecretRef: "openai");

    private static ModelRequest Request(string? instructions) =>
        new(System, [new UserMessage("Hello."), new TailMessage("<harness-state>\nmode: interactive\n</harness-state>")], [], 4_096, ModelEffort.Medium, instructions);

    private static JsonNode Json(byte[] body) => JsonNode.Parse(body)!;

    [Fact]
    public void On_chat_completions_the_instructions_follow_the_system_prompt_in_its_one_first_system_message()
    {
        JsonArray messages = Json(OpenAiRequest.Body(Request(Instructions), ProviderProfile.LocalDefault))["messages"]!.AsArray();

        Assert.Equal("system", (string?)messages[0]!["role"]);
        Assert.Equal(System + "\n\n" + Instructions, (string?)messages[0]!["content"]);
        Assert.Single(messages, static message => (string?)message!["role"] is "system");
    }

    [Fact]
    public void On_responses_the_instructions_follow_the_system_prompt_in_its_one_developer_message()
    {
        JsonArray input = Json(ResponsesRequest.Body(Request(Instructions), Responses))["input"]!.AsArray();

        Assert.Equal("developer", (string?)input[0]!["role"]);
        Assert.Equal(System + "\n\n" + Instructions, (string?)input[0]!["content"]);
        Assert.Single(input, static item => (string?)item!["role"] is "developer");
    }

    [Fact]
    public void On_anthropic_the_system_is_the_system_prompt_block_then_the_instructions_block()
    {
        JsonNode body = Json(AnthropicRequest.Body(Request(Instructions), ProviderProfile.AnthropicDefault));

        JsonArray system = body["system"]!.AsArray();
        Assert.Equal([System, Instructions], system.Select(static block => (string?)block!["text"]), StringComparer.Ordinal);
        Assert.All(system, static block => Assert.Equal("text", (string?)block!["type"]));
        Assert.DoesNotContain(Instructions, body["messages"]!.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void On_gemini_the_system_instruction_is_the_system_prompt_part_then_the_instructions_part()
    {
        JsonNode body = Json(GeminiRequest.Body(Request(Instructions), Gemini.RequestTests.Profile));

        Assert.Equal([System, Instructions], body["systemInstruction"]!["parts"]!.AsArray().Select(static part => (string?)part!["text"]), StringComparer.Ordinal);
        Assert.DoesNotContain(Instructions, body["contents"]!.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Without_instructions_every_wire_sends_what_it_sent_before_them()
    {
        ModelRequest without = Request(null);

        Assert.Equal(System, (string?)Json(OpenAiRequest.Body(without, ProviderProfile.LocalDefault))["messages"]![0]!["content"]);
        Assert.Equal(System, (string?)Json(AnthropicRequest.Body(without, ProviderProfile.AnthropicDefault))["system"]);
        Assert.Equal([System], Json(GeminiRequest.Body(without, Gemini.RequestTests.Profile))["systemInstruction"]!["parts"]!.AsArray().Select(static part => (string?)part!["text"]), StringComparer.Ordinal);
        Assert.Single(Json(ResponsesRequest.Body(without, Responses))["input"]!.AsArray(), static item => (string?)item!["role"] is "developer");
        Assert.Equal(System, without.JoinedSystem());
    }

    [Fact]
    public void With_instructions_each_wire_begins_the_system_with_the_same_bytes_whatever_the_workspace()
    {
        string one = Instructions;
        string other = "<project-instructions>\nUse cargo.\n</project-instructions>";

        Assert.Equal(
            Json(AnthropicRequest.Body(Request(one), ProviderProfile.AnthropicDefault))["system"]![0]!.ToJsonString(),
            Json(AnthropicRequest.Body(Request(other), ProviderProfile.AnthropicDefault))["system"]![0]!.ToJsonString());
        Assert.Equal(
            Json(GeminiRequest.Body(Request(one), Gemini.RequestTests.Profile))["systemInstruction"]!["parts"]![0]!.ToJsonString(),
            Json(GeminiRequest.Body(Request(other), Gemini.RequestTests.Profile))["systemInstruction"]!["parts"]![0]!.ToJsonString());
        Assert.StartsWith(System + "\n\n", (string?)Json(OpenAiRequest.Body(Request(other), ProviderProfile.LocalDefault))["messages"]![0]!["content"], StringComparison.Ordinal);
        Assert.Equal(
            ModelCodec.EncodeTools(Request(one).Tools),
            ModelCodec.EncodeTools(Request(other).Tools));
    }

    [Fact]
    public void The_request_digest_is_unchanged_without_instructions_and_covers_them_with_them()
    {
        byte[] without = ModelCodec.EncodeSummary(Request(null));

        Assert.DoesNotContain("instructions", Encoding.UTF8.GetString(without), StringComparison.Ordinal);
        Assert.NotEqual(without, ModelCodec.EncodeSummary(Request(Instructions)));
        Assert.NotEqual(ModelCodec.EncodeSummary(Request(Instructions)), ModelCodec.EncodeSummary(Request(Instructions + " ")));
    }
}
