using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Providers.Gemini;

namespace Ag1.Providers.Tests.Gemini;

/// <summary>
/// The Gemini request (native adapters of 2026-12-03): bodies serialise byte for byte to the shapes Google's documentation of
/// 2026-12-03 gives; thought signatures go back on the part they came on, and never two on one part; ids the adapter made are never
/// sent back, ids Gemini gave are; reasoning text and other wires' opaque blocks are never sent; a thinking level only when the model
/// accepts it, and no thinking at all on a silent wire; one request's head and history are a byte prefix of the next one's.
/// </summary>
public sealed class RequestTests
{
    private const string System = "You are a careful engineer.";
    private const string Minted = "gemini-call-0011223344556677-1";

    private static readonly ToolDefinition Read = new("read", "Read a file.", Json("""{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}"""));
    private static readonly ToolDefinition Ls = new("ls", "List a folder.", Json("""{"type":"object","properties":{}}"""));
    private static readonly ReasoningWire ProLevels = new("thinking_level", ["low", "high"]);
    private static readonly ReasoningWire FlashLevels = new("thinking_level", ["minimal", "low", "medium", "high"]);

    internal static ProviderProfile Profile { get; } = new(
        "gemini", ProviderProtocol.Gemini, new Uri("https://generativelanguage.googleapis.com/v1beta"), "gemini-3-pro-preview", 1_048_576, 65_536, SecretRef: "gemini", Reasoning: ProLevels);

    [Fact]
    public void An_explicit_request_can_require_the_single_local_image_function()
    {
        var image = Read with { Name = "generate_image" };
        var request = new ModelRequest(System, [new UserMessage("Draw a cow")], [Ls], 1000, ModelEffort.None);
        using JsonDocument body = JsonDocument.Parse(GeminiRequest.Body(request.WithRequiredFunction(image), Profile));
        var choice = body.RootElement.GetProperty("toolConfig").GetProperty("functionCallingConfig");
        Assert.Equal("ANY", choice.GetProperty("mode").GetString());
        Assert.Equal(image.Name, choice.GetProperty("allowedFunctionNames")[0].GetString());
        Assert.Null(request.FunctionForTurn());
    }

    [Fact]
    public void A_tool_round_with_a_signed_call_a_minted_id_and_a_given_one_serialises_byte_for_byte()
    {
        var request = new ModelRequest(
            System,
            [
                new UserMessage("Read a.txt and b.txt."),
                new AssistantMessage(
                [
                    new ThinkingBlock("Plan the reads."),
                    new OpaqueBlock("""{"thoughtSignature":"c2lnLTE="}"""),
                    new ToolCallBlock(Minted, "read", """{"path":"a.txt"}"""),
                    new ToolCallBlock("fc-2", "read", """{"path":"b.txt"}"""),
                ]),
                new ToolResultMessage(Minted, "one", IsError: false),
                new ToolResultMessage("fc-2", "b.txt was not found.", IsError: true),
                new TailMessage("STATE"),
            ],
            [Read, Ls],
            4_096,
            ModelEffort.High);

        string expected =
            """{"systemInstruction":{"parts":[{"text":"You are a careful engineer."}]},"tools":[{"functionDeclarations":["""
            + """{"name":"read","description":"Read a file.","parametersJsonSchema":{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}},"""
            + """{"name":"ls","description":"List a folder.","parametersJsonSchema":{"type":"object","properties":{}}}]}],"contents":["""
            + """{"role":"user","parts":[{"text":"Read a.txt and b.txt."}]},"""
            + """{"role":"model","parts":[{"functionCall":{"name":"read","args":{"path":"a.txt"}},"thoughtSignature":"c2lnLTE="},{"functionCall":{"name":"read","args":{"path":"b.txt"},"id":"fc-2"}}]},"""
            + """{"role":"user","parts":[{"functionResponse":{"name":"read","response":{"output":"one"}}},{"functionResponse":{"name":"read","id":"fc-2","response":{"error":"b.txt was not found."}}},{"text":"STATE"}]}],"generationConfig":"""
            + """{"maxOutputTokens":4096,"thinkingConfig":{"thinkingLevel":"high","includeThoughts":true}}}""";

        Assert.Equal(expected, Encoding.UTF8.GetString(GeminiRequest.Body(request, Profile)));
    }

    [Fact]
    public void Signatures_stay_on_their_own_parts_and_reasoning_and_other_wires_blocks_are_never_sent()
    {
        var request = new ModelRequest(
            string.Empty,
            [
                new UserMessage("Hi."),
                new TailMessage("OLD STATE"),
                new AssistantMessage(
                [
                    new TextBlock("Hello "),
                    new OpaqueBlock("""{"type":"redacted_thinking","data":"EmwKAhgB"}"""),
                    new OpaqueBlock("""{"type":"reasoning","encrypted_content":"gAAAAB"}"""),
                    new ThinkingBlock("Signed, from Anthropic.", "EqQBCgIYAhIM"),
                    new TextBlock("there."),
                    new OpaqueBlock("""{"thoughtSignature":"c2lnLTI="}"""),
                ]),
                new UserMessage("Again."),
                new AssistantMessage(
                [
                    new OpaqueBlock("""{"thoughtSignature":"c2lnLTM="}"""),
                    new OpaqueBlock("""{"thoughtSignature":"bm90LW9ubHk=","other":1}"""),
                    new OpaqueBlock("""{"thoughtSignature":"c2lnLTQ="}"""),
                    new TextBlock("Done."),
                    new ToolCallBlock("fc-1", "ls", "[1]"),
                ]),
                new ToolResultMessage("fc-1", "a.txt", IsError: false),
                new TailMessage("STATE"),
            ],
            [],
            200_000,
            ModelEffort.High);

        string expected =
            """{"contents":["""
            + """{"role":"user","parts":[{"text":"Hi."}]},"""
            + """{"role":"model","parts":[{"text":"Hello "},{"text":"there."},{"text":"","thoughtSignature":"c2lnLTI="}]},"""
            + """{"role":"user","parts":[{"text":"Again."}]},"""
            + """{"role":"model","parts":[{"text":"","thoughtSignature":"c2lnLTM="},{"text":"Done.","thoughtSignature":"c2lnLTQ="},{"functionCall":{"name":"ls","args":{},"id":"fc-1"}}]},"""
            + """{"role":"user","parts":[{"functionResponse":{"name":"ls","id":"fc-1","response":{"output":"a.txt"}}},{"text":"STATE"}]}],"generationConfig":"""
            + """{"maxOutputTokens":65536}}""";

        Assert.Equal(expected, Encoding.UTF8.GetString(GeminiRequest.Body(request, Profile with { Reasoning = null })));
    }

    [Theory]
    [InlineData("pro", ModelEffort.High, """{"thinkingLevel":"high","includeThoughts":true}""")]
    [InlineData("pro", ModelEffort.Low, """{"thinkingLevel":"low","includeThoughts":true}""")]
    [InlineData("pro", ModelEffort.Medium, """{"includeThoughts":true}""")]
    [InlineData("pro", ModelEffort.Minimal, """{"includeThoughts":true}""")]
    [InlineData("pro", ModelEffort.XHigh, """{"includeThoughts":true}""")]
    [InlineData("pro", ModelEffort.None, """{"includeThoughts":true}""")]
    [InlineData("flash", ModelEffort.Minimal, """{"thinkingLevel":"minimal","includeThoughts":true}""")]
    [InlineData("flash", ModelEffort.Medium, """{"thinkingLevel":"medium","includeThoughts":true}""")]
    [InlineData("flash", ModelEffort.Off, """{"includeThoughts":true}""")]
    [InlineData("silent", ModelEffort.High, "")]
    [InlineData("none", ModelEffort.High, "")]
    public void A_level_is_sent_only_when_the_wire_allows_it_and_a_silent_wire_sends_no_thinking(string wire, ModelEffort effort, string thinkingConfig)
    {
        string thinking = thinkingConfig.Length > 0 ? "\"thinkingConfig\":" + thinkingConfig : string.Empty;
        ReasoningWire? reasoning = wire switch
        {
            "pro" => ProLevels,
            "flash" => FlashLevels,
            "silent" => ReasoningWire.Silent,
            _ => null,
        };
        var request = new ModelRequest(System, [new UserMessage("Hi.")], [], 1_000, effort);

        string body = Encoding.UTF8.GetString(GeminiRequest.Body(request, Profile with { Reasoning = reasoning }));

        string config = thinking.Length > 0 ? "\"maxOutputTokens\":1000," + thinking : "\"maxOutputTokens\":1000";
        Assert.EndsWith(",\"generationConfig\":{" + config + "}}", body, StringComparison.Ordinal);
        Assert.DoesNotContain("thinkingBudget", body, StringComparison.Ordinal);
    }

    [Fact]
    public void One_request_s_head_and_history_are_a_byte_prefix_of_the_next_one_s()
    {
        ModelMessage[] first =
        [
            new UserMessage("Read a.txt."),
            new AssistantMessage([new ThinkingBlock("Plan."), new OpaqueBlock("""{"thoughtSignature":"c2lnLTE="}"""), new ToolCallBlock(Minted, "read", """{"path":"a.txt"}""")]),
            new ToolResultMessage(Minted, "one", IsError: false),
        ];
        ModelMessage[] second = [.. first, new TailMessage("TAIL-1"), new AssistantMessage([new TextBlock("It says one."), new OpaqueBlock("""{"thoughtSignature":"c2lnLTI="}""")]), new UserMessage("Thanks.")];

        string one = Encoding.UTF8.GetString(GeminiRequest.Body(new ModelRequest(System, [.. first, new TailMessage("TAIL-1")], [Read, Ls], 4_096, ModelEffort.High), Profile));
        string two = Encoding.UTF8.GetString(GeminiRequest.Body(new ModelRequest(System, [.. second, new TailMessage("TAIL-2")], [Read, Ls], 4_096, ModelEffort.Low), Profile));

        string headAndHistory = one[..one.IndexOf(",{\"text\":\"TAIL-1\"}", StringComparison.Ordinal)];
        Assert.StartsWith(headAndHistory, two, StringComparison.Ordinal);
        Assert.StartsWith("{\"systemInstruction\":", headAndHistory, StringComparison.Ordinal);
        Assert.True(headAndHistory.IndexOf("\"tools\":", StringComparison.Ordinal) < headAndHistory.IndexOf("\"contents\":", StringComparison.Ordinal));
        Assert.DoesNotContain("generationConfig", headAndHistory, StringComparison.Ordinal);
        Assert.DoesNotContain("TAIL-1", two, StringComparison.Ordinal);
    }

    [Fact]
    public void A_request_that_ends_with_an_answer_or_answers_no_call_is_refused()
    {
        var prefill = new ModelRequest(System, [new UserMessage("Hi."), new AssistantMessage([new TextBlock("Sure, ")])], [], 100, ModelEffort.None);
        var orphan = new ModelRequest(System, [new UserMessage("Hi."), new AssistantMessage([new ToolCallBlock("fc-1", "ls", "{}")]), new ToolResultMessage("fc-9", "a.txt", IsError: false)], [], 100, ModelEffort.None);

        Assert.Equal(ErrorCodes.ProviderRequestInvalid, Assert.Throws<Ag1Exception>(() => GeminiRequest.Build(prefill, Profile)).Code);
        Assert.Equal(ErrorCodes.ProviderRequestInvalid, Assert.Throws<Ag1Exception>(() => GeminiRequest.Build(orphan, Profile)).Code);
    }

    [Fact]
    public void The_request_goes_to_the_model_s_streaming_address_with_the_key_named_by_reference()
    {
        var request = new ModelRequest(System, [new UserMessage("Hi.")], [], 100, ModelEffort.None);

        EgressRequest sent = GeminiRequest.Build(request, Profile);

        Assert.Equal(("POST", "https://generativelanguage.googleapis.com/v1beta/models/gemini-3-pro-preview:streamGenerateContent?alt=sse"), (sent.Method, sent.Uri.AbsoluteUri));
        Assert.Equal("?alt=sse", sent.Uri.Query);
        Assert.Equal([new("content-type", "application/json"), new("accept", "text/event-stream")], sent.Headers);
        Assert.Equal([new SecretHeader("x-goog-api-key", "gemini")], sent.SecretHeaders);
        Assert.Equal(["https://generativelanguage.googleapis.com"], sent.Scope.Origins);
        Assert.False(sent.Scope.Local);
        Assert.Equal(GeminiRequest.Body(request, Profile), sent.Body!.Value.ToArray());

        // A path in the base URL is kept; none gets the default version; a model as the model list names it is the same model.
        Assert.Equal("https://gateway.example.test/google/v1/models/gemini-3-pro-preview:streamGenerateContent?alt=sse", GeminiRequest.Endpoint(Profile with { BaseUrl = new Uri("https://gateway.example.test/google/v1/") }).AbsoluteUri);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-3-flash:streamGenerateContent?alt=sse", GeminiRequest.Endpoint(Profile with { BaseUrl = new Uri("https://generativelanguage.googleapis.com"), Model = "models/gemini-3-flash" }).AbsoluteUri);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/a%3Fb%2Fc:streamGenerateContent?alt=sse", GeminiRequest.Endpoint(Profile with { Model = "a?b/c" }).AbsoluteUri);
        Assert.Empty(GeminiRequest.Build(request, Profile with { SecretRef = null }).SecretHeaders);
    }

    [Fact]
    public void Only_a_signature_alone_in_its_block_is_read_as_one()
    {
        Assert.Equal("c2ln", GeminiContents.SignatureOf("""{"thoughtSignature":"c2ln"}"""));
        Assert.Null(GeminiContents.SignatureOf("""{"thoughtSignature":""}"""));
        Assert.Null(GeminiContents.SignatureOf("""{"thoughtSignature":5}"""));
        Assert.Null(GeminiContents.SignatureOf("""{"thoughtSignature":"c2ln","type":"thinking"}"""));
        Assert.Null(GeminiContents.SignatureOf("""{"type":"redacted_thinking","data":"x"}"""));
        Assert.Null(GeminiContents.SignatureOf("""["c2ln"]"""));
        Assert.Null(GeminiContents.SignatureOf("not json"));
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
