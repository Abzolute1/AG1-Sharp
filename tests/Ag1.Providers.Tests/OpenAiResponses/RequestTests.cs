using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Providers.OpenAiResponses;

namespace Ag1.Providers.Tests.OpenAiResponses;

/// <summary>
/// The OpenAI Responses request (native adapters of 2026-12-03; written from OpenAI's reference of 2026-12-03, never live-verified):
/// bodies byte for byte, the system prompt as the first developer message, an earlier answer's reasoning item sent back verbatim and
/// another wire's reasoning never, the effort only where the model's wire takes it, and one request's head and history a byte prefix
/// of the next one's.
/// </summary>
public sealed class RequestTests
{
    private const string System = "You are a careful engineer.";

    /// <summary>A reasoning item as the provider wrote it, its spacing and its characters its own, which the request must keep.</summary>
    private const string Reasoning = """{"id":"rs_1","type":"reasoning","summary":[{"type":"summary_text","text":"Plan — read first."}], "encrypted_content":"gAAAA+/b=="}""";

    private static readonly ToolDefinition Read = new("read", "Read a file.", Json("""{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}"""));
    private static readonly ProviderProfile OpenAi = new(
        "openai", ProviderProtocol.OpenAiResponses, new Uri("https://api.openai.com/v1"), "gpt-6.2-astra", 400_000, 128_000, SecretRef: "openai",
        Reasoning: new ReasoningWire("reasoning.effort", ["none", "low", "medium", "high", "xhigh"]));

    [Fact]
    public void Native_edits_include_the_previous_picture_on_the_latest_user_message_only()
    {
        byte[] bytes = [1, 2, 3];
        var source = new ImagePart("previous.png", "image/png", Domain.Primitives.Sha256Digest.Compute(bytes), 512, 512);
        var images = new ImageTool(512, 512, OpenAiModel: "gpt-image-2") { Required = true, Source = source.Filled(bytes) };
        var request = new ModelRequest(System, [new UserMessage("Draw a cow"), new UserMessage("Make it golden"), new TailMessage("State")], [], 1_000, ModelEffort.None);
        using JsonDocument sent = JsonDocument.Parse(ResponsesRequest.Body(request.WithImages(images), OpenAi));
        var body = sent.RootElement;
        Assert.Equal("edit", body.GetProperty("tools")[0].GetProperty("action").GetString());
        var input = body.GetProperty("input");
        Assert.Equal("Draw a cow", input[1].GetProperty("content").GetString());
        JsonElement edit = input[2].GetProperty("content");
        Assert.Equal("data:image/png;base64,AQID", edit[0].GetProperty("image_url").GetString());
        Assert.Equal("Make it golden", edit[1].GetProperty("text").GetString());
        Assert.Equal("State", input[3].GetProperty("content").GetString());
        Assert.DoesNotContain("base64", Encoding.UTF8.GetString(ResponsesRequest.Body(request, OpenAi)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_owner_can_enable_an_image_tool_on_the_selected_first_party_chat_model(bool direct)
    {
        var images = new ImageTool(512, 512, 7860, "gpt-image-2.5-flare") { Required = direct };
        var request = new ModelRequest(System, [new UserMessage("Make a picture of a cow")], [Read], 1_000, ModelEffort.None).WithImages(images);
        using JsonDocument sent = JsonDocument.Parse(ResponsesRequest.Body(request, OpenAi));
        JsonElement body = sent.RootElement;
        Assert.False(body.GetProperty("store").GetBoolean());
        Assert.False(body.GetProperty("parallel_tool_calls").GetBoolean());
        Assert.Equal(2, body.GetProperty("tools").GetArrayLength());
        JsonElement image = body.GetProperty("tools")[0];
        Assert.Equal("image_generation", image.GetProperty("type").GetString());
        Assert.Equal("gpt-image-2.5-flare", image.GetProperty("model").GetString());
        Assert.Equal(direct ? "generate" : "auto", image.GetProperty("action").GetString());
        Assert.Equal(direct, body.TryGetProperty("tool_choice", out JsonElement choice));
        if (direct)
        {
            Assert.Equal("image_generation", choice.GetProperty("type").GetString());
        }

        Assert.DoesNotContain("7860", body.GetRawText(), StringComparison.Ordinal);
        byte[] ordinary = ResponsesRequest.Body(request.WithImages(null), OpenAi);
        Assert.Equal(ordinary, ResponsesRequest.Body(request.WithImages(images with { OpenAiModel = null }), OpenAi));
        Assert.Equal(ordinary, ResponsesRequest.Body(request, OpenAi with { BaseUrl = new Uri("https://example.test") }));
    }

    [Fact]
    public void A_tool_round_serialises_byte_for_byte_with_the_reasoning_item_verbatim_and_other_wires_reasoning_left_out()
    {
        var request = new ModelRequest(
            System,
            [
                new UserMessage("Read a.txt."),
                new TailMessage("STATE-0"),
                new AssistantMessage(
                [
                    new ThinkingBlock("Signed, from Anthropic.", "EqQBCgIYAhIM"),
                    new OpaqueBlock("""{"type":"redacted_thinking","data":"EmwKAhgB"}"""),
                    new OpaqueBlock("""{"thoughtSignature":"c2lnbmVk"}"""),
                    new OpaqueBlock(Reasoning),
                    new ThinkingBlock("Plan — read first."),
                    new TextBlock("Reading "),
                    new TextBlock("now."),
                    new ToolCallBlock("call_1", "read", """{"path":"a.txt"}"""),
                ]),
                new ToolResultMessage("call_1", "<untrusted>one</untrusted>", IsError: false),
                new TailMessage("STATE-1"),
            ],
            [Read],
            4_096,
            ModelEffort.High);

        string body = Encoding.UTF8.GetString(ResponsesRequest.Body(request, OpenAi));

        Assert.Equal(
            "{\"model\":\"gpt-6.2-astra\","
            + "\"tools\":[{\"type\":\"function\",\"name\":\"read\",\"description\":\"Read a file.\",\"parameters\":{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"}},\"required\":[\"path\"]},\"strict\":false}],"
            + "\"input\":["
            + "{\"role\":\"developer\",\"content\":\"You are a careful engineer.\"},"
            + "{\"role\":\"user\",\"content\":\"Read a.txt.\"},"
            + Reasoning + ","
            + "{\"role\":\"assistant\",\"content\":\"Reading now.\"},"
            + "{\"type\":\"function_call\",\"call_id\":\"call_1\",\"name\":\"read\",\"arguments\":\"{\\u0022path\\u0022:\\u0022a.txt\\u0022}\"},"
            + "{\"type\":\"function_call_output\",\"call_id\":\"call_1\",\"output\":\"\\u003Cuntrusted\\u003Eone\\u003C/untrusted\\u003E\"},"
            + "{\"role\":\"user\",\"content\":\"STATE-1\"}],"
            + "\"reasoning\":{\"effort\":\"high\",\"summary\":\"auto\"},"
            + "\"include\":[\"reasoning.encrypted_content\"],"
            + "\"store\":false,\"stream\":true,\"max_output_tokens\":4096}",
            body);
        Assert.DoesNotContain("EqQBCgIYAhIM", body, StringComparison.Ordinal);
        Assert.DoesNotContain("redacted_thinking", body, StringComparison.Ordinal);
        Assert.DoesNotContain("thoughtSignature", body, StringComparison.Ordinal);
        Assert.DoesNotContain("STATE-0", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_system_prompt_or_tools_the_body_holds_only_the_conversation_and_the_request_s_own_members()
    {
        var request = new ModelRequest(string.Empty, [new UserMessage("Hi.")], [], 200_000, ModelEffort.None);

        string body = Encoding.UTF8.GetString(ResponsesRequest.Body(request, OpenAi with { Reasoning = null }));

        Assert.Equal("{\"model\":\"gpt-6.2-astra\",\"input\":[{\"role\":\"user\",\"content\":\"Hi.\"}],\"store\":false,\"stream\":true,\"max_output_tokens\":128000}", body);
    }

    [Theory]
    [InlineData(ModelEffort.High, "low,medium,high", "\"reasoning\":{\"effort\":\"high\",\"summary\":\"auto\"},\"include\":[\"reasoning.encrypted_content\"],")]
    [InlineData(ModelEffort.Off, "none,low,medium,high", "\"reasoning\":{\"effort\":\"none\",\"summary\":\"auto\"},\"include\":[\"reasoning.encrypted_content\"],")]
    [InlineData(ModelEffort.Minimal, "minimal,low", "\"reasoning\":{\"effort\":\"minimal\",\"summary\":\"auto\"},\"include\":[\"reasoning.encrypted_content\"],")]
    [InlineData(ModelEffort.Off, "low,medium,high", "\"reasoning\":{\"summary\":\"auto\"},\"include\":[\"reasoning.encrypted_content\"],")]
    [InlineData(ModelEffort.Max, "low,medium,high,xhigh", "\"reasoning\":{\"summary\":\"auto\"},\"include\":[\"reasoning.encrypted_content\"],")]
    [InlineData(ModelEffort.None, "low,medium,high", "\"reasoning\":{\"summary\":\"auto\"},\"include\":[\"reasoning.encrypted_content\"],")]
    [InlineData(ModelEffort.High, null, "")]
    public void The_effort_is_sent_only_when_the_model_s_wire_takes_it_and_a_silent_wire_sends_no_reasoning_at_all(ModelEffort effort, string? levels, string reasoning)
    {
        ReasoningWire wire = levels is null ? ReasoningWire.Silent : new ReasoningWire("reasoning.effort", levels.Split(','));
        var request = new ModelRequest(System, [new UserMessage("Go.")], [], 1_000, effort);

        string body = Encoding.UTF8.GetString(ResponsesRequest.Body(request, OpenAi with { Reasoning = wire }));

        Assert.EndsWith("{\"role\":\"user\",\"content\":\"Go.\"}]," + reasoning + "\"store\":false,\"stream\":true,\"max_output_tokens\":1000}", body, StringComparison.Ordinal);
    }

    [Fact]
    public void One_request_s_head_and_history_are_a_byte_prefix_of_the_next_one_s()
    {
        ModelMessage[] first = [new UserMessage("Read a.txt.")];
        ModelMessage[] second =
        [
            .. first,
            new TailMessage("TAIL-1"),
            new AssistantMessage([new OpaqueBlock(Reasoning), new ThinkingBlock("Plan."), new ToolCallBlock("call_1", "read", """{"path":"a.txt"}""")]),
            new ToolResultMessage("call_1", "one", IsError: false),
        ];
        ModelMessage[] third = [.. second, new TailMessage("TAIL-2"), new AssistantMessage([new TextBlock("It says one.")]), new UserMessage("Thanks.")];
        string one = Body([.. first, new TailMessage("TAIL-1")], ModelEffort.High);
        string two = Body([.. second, new TailMessage("TAIL-2")], ModelEffort.Low);
        string three = Body([.. third, new TailMessage("TAIL-3")], ModelEffort.Off);

        string Head(string body, string tail) => body[..body.IndexOf(",{\"role\":\"user\",\"content\":\"" + tail + "\"}]", StringComparison.Ordinal)];
        Assert.StartsWith(Head(one, "TAIL-1"), two, StringComparison.Ordinal);
        Assert.StartsWith(Head(two, "TAIL-2"), three, StringComparison.Ordinal);
        Assert.StartsWith("{\"model\":\"gpt-6.2-astra\",\"tools\":[", one, StringComparison.Ordinal);
        Assert.DoesNotContain("TAIL-1", two, StringComparison.Ordinal);
        Assert.DoesNotContain("TAIL-2", three, StringComparison.Ordinal);

        static string Body(ModelMessage[] messages, ModelEffort effort) =>
            Encoding.UTF8.GetString(ResponsesRequest.Body(new ModelRequest(System, messages, [Read], 4_096, effort), OpenAi));
    }

    [Fact]
    public void A_call_s_arguments_are_its_text_when_that_is_one_object_and_the_empty_object_otherwise()
    {
        var request = new ModelRequest(
            string.Empty,
            [
                new UserMessage("Go."),
                new AssistantMessage([new ToolCallBlock("a", "read", string.Empty), new ToolCallBlock("b", "read", "{\"path\": \"a.t"), new ToolCallBlock("c", "read", "[1]"), new ToolCallBlock("d", "read", "{ \"path\" : \"a.txt\" }")]),
                new ToolResultMessage("a", "1", IsError: false),
            ],
            [Read],
            100,
            ModelEffort.None);

        using JsonDocument body = JsonDocument.Parse(ResponsesRequest.Body(request, OpenAi));

        Assert.Equal(
            ["{}", "{}", "{}", "{ \"path\" : \"a.txt\" }"],
            body.RootElement.GetProperty("input").EnumerateArray().Skip(1).Take(4).Select(static call => call.GetProperty("arguments").GetString()!),
            StringComparer.Ordinal);
    }

    [Fact]
    public void A_request_that_ends_with_an_answer_is_refused()
    {
        var prefill = new ModelRequest(System, [new UserMessage("Hi."), new AssistantMessage([new TextBlock("Sure, ")])], [], 100, ModelEffort.None);

        Assert.Equal(ErrorCodes.ProviderRequestInvalid, Assert.Throws<Ag1Exception>(() => ResponsesRequest.Build(prefill, OpenAi)).Code);
    }

    [Fact]
    public void The_request_goes_to_responses_under_the_base_path_with_the_key_named_by_reference()
    {
        var request = new ModelRequest(System, [new UserMessage("Hi.")], [], 100, ModelEffort.None);

        EgressRequest sent = ResponsesRequest.Build(request, OpenAi);
        EgressRequest gateway = ResponsesRequest.Build(request, OpenAi with { BaseUrl = new Uri("https://gateway.example.test/openai/v1/"), SecretRef = null });

        Assert.Equal(("POST", "https://api.openai.com/v1/responses"), (sent.Method, sent.Uri.AbsoluteUri));
        Assert.Equal([new("content-type", "application/json"), new("accept", "text/event-stream")], sent.Headers);
        Assert.Equal([new SecretHeader("authorization", "openai", "Bearer ")], sent.SecretHeaders);
        Assert.DoesNotContain(sent.Headers, static header => string.Equals(header.Key, "authorization", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["https://api.openai.com"], sent.Scope.Origins);
        Assert.Equal(ResponsesRequest.Body(request, OpenAi), sent.Body!.Value.ToArray());
        Assert.Equal("https://gateway.example.test/openai/v1/responses", gateway.Uri.AbsoluteUri);
        Assert.Empty(gateway.SecretHeaders);
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
