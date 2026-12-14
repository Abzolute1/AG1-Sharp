using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tests.Model;

/// <summary>
/// Design spec P3.4 contract 5: the provider-neutral model contract has one byte form, and a request has one
/// digest that changes exactly when the request does.
/// </summary>
public sealed class ModelCodecTests
{
    private static readonly JsonElement ReadSchema = Json("""{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}""");

    private static ModelRequest Request(params ModelMessage[] messages) =>
        new("You are a careful engineer.", messages, [new ToolDefinition("read", "Read a file.", ReadSchema)], MaxOutputTokens: 4_096, ModelEffort.Medium);

    [Fact]
    public void Each_kind_of_message_has_the_canonical_form_the_contract_names()
    {
        var assistant = new AssistantMessage([new ThinkingBlock("hm"), new TextBlock("I will read it."), new ToolCallBlock("call_1", "read", Json("""{"path":"a.txt"}"""))]);

        Assert.Equal("""{"role":"user","text":"hello"}""", Text(ModelCodec.EncodeMessage(new UserMessage("hello"))));
        Assert.Equal(
            """{"blocks":[{"text":"hm","type":"thinking"},{"text":"I will read it.","type":"text"},{"arguments":"{\"path\":\"a.txt\"}","id":"call_1","name":"read","type":"tool-call"}],"role":"assistant"}""",
            Text(ModelCodec.EncodeMessage(assistant)));
        Assert.Equal(
            """{"content":"<untrusted>x</untrusted>","isError":false,"role":"tool-result","toolCallId":"call_1"}""",
            Text(ModelCodec.EncodeMessage(new ToolResultMessage("call_1", "<untrusted>x</untrusted>", IsError: false))));
        Assert.Equal(
            """[{"description":"Read a file.","inputSchema":{"properties":{"path":{"type":"string"}},"required":["path"],"type":"object"},"name":"read"}]""",
            Text(ModelCodec.EncodeTools(Request().Tools)));
    }

    [Theory]
    [InlineData("""{ "path" : "a.txt" ,  "offset":1 }""")]
    [InlineData("{\"b\":2,\n\t\"a\":1}")]
    [InlineData("""{"n":12345678901234567890123456789,"f":1.0,"e":1E+400,"z":-0,"s":"\u00e9\/"}""")]
    [InlineData(" {\"path\":\"a.txt\"}\n")]
    [InlineData("")]
    [InlineData("not json at all")]
    public void A_tool_call_is_stored_and_read_back_in_the_model_s_own_spelling_byte_for_byte(string written)
    {
        var call = new ToolCallBlock("call_1", "read", written);

        byte[] stored = ModelCodec.EncodeMessage(new AssistantMessage([call]));
        var read = (ToolCallBlock)((AssistantMessage)ModelCodec.DecodeMessage(stored)).Blocks[0];

        Assert.True(CanonicalJson.IsCanonical(stored));
        Assert.Equal(written, read.ArgumentsText);
        Assert.Equal(call, read);
        Assert.Equal(stored, ModelCodec.EncodeMessage(new AssistantMessage([read])));
    }

    [Fact]
    public void The_arguments_a_tool_is_given_are_read_from_the_text_and_what_is_not_json_is_a_string_no_schema_accepts()
    {
        Assert.Equal(JsonValueKind.Object, new ToolCallBlock("c", "read", string.Empty).Arguments.ValueKind);
        Assert.Empty(new ToolCallBlock("c", "read", string.Empty).Arguments.EnumerateObject());
        Assert.Equal("a.txt", new ToolCallBlock("c", "read", """{ "path" : "a.txt" }""").Arguments.GetProperty("path").GetString());
        Assert.Equal("not json at all", new ToolCallBlock("c", "read", "not json at all").Arguments.GetString());
        Assert.Equal("""{"path":"a.txt"}""", new ToolCallBlock("c", "read", Json("""{"path":"a.txt"}""")).ArgumentsText);
    }

    [Fact]
    public void The_summary_names_the_digest_of_each_part_and_the_request_digest_is_its_hash()
    {
        ModelRequest request = Request(new UserMessage("hello"));

        string summary = Text(ModelCodec.EncodeSummary(request));

        Assert.True(CanonicalJson.IsCanonical(ModelCodec.EncodeSummary(request)));
        Assert.Equal(Sha256Digest.Compute(ModelCodec.EncodeSummary(request)), ModelCodec.RequestDigest(request));
        Assert.Contains("\"effort\":\"Medium\"", summary, StringComparison.Ordinal);
        Assert.Contains("\"maxOutputTokens\":4096", summary, StringComparison.Ordinal);
        Assert.Contains("\"messageCount\":1", summary, StringComparison.Ordinal);
        Assert.Contains($"\"system\":\"{Sha256Digest.Compute(Encoding.UTF8.GetBytes(request.System))}\"", summary, StringComparison.Ordinal);
        Assert.Contains($"\"tools\":\"{Sha256Digest.Compute(ModelCodec.EncodeTools(request.Tools))}\"", summary, StringComparison.Ordinal);
        Assert.Contains($"\"messages\":\"{ModelCodec.MessagesDigest(request.Messages)}\"", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void The_request_digest_changes_exactly_when_the_request_does()
    {
        ModelRequest request = Request(new UserMessage("hello"), new AssistantMessage([new TextBlock("hi")]));
        Sha256Digest digest = ModelCodec.RequestDigest(request);

        Assert.Equal(digest, ModelCodec.RequestDigest(Request(new UserMessage("hello"), new AssistantMessage([new TextBlock("hi")]))));
        Assert.NotEqual(digest, ModelCodec.RequestDigest(request with { System = request.System + " " }));
        Assert.NotEqual(digest, ModelCodec.RequestDigest(request with { MaxOutputTokens = 4_097 }));
        Assert.NotEqual(digest, ModelCodec.RequestDigest(request with { Effort = ModelEffort.High }));
        Assert.NotEqual(digest, ModelCodec.RequestDigest(request with { Tools = [] }));
        Assert.NotEqual(digest, ModelCodec.RequestDigest(request with { Tools = [new ToolDefinition("read", "Read a file!", ReadSchema)] }));
        Assert.NotEqual(digest, ModelCodec.RequestDigest(Request(new UserMessage("hello"), new AssistantMessage([new TextBlock("hi!")]))));
        Assert.NotEqual(digest, ModelCodec.RequestDigest(Request(new AssistantMessage([new TextBlock("hi")]), new UserMessage("hello"))));
        Assert.NotEqual(digest, ModelCodec.RequestDigest(Request(new UserMessage("hello"))));
        Assert.NotEqual(ModelCodec.RequestDigest(Request(new UserMessage("ab"), new UserMessage("c"))), ModelCodec.RequestDigest(Request(new UserMessage("a"), new UserMessage("bc"))));
    }

    [Fact]
    public void A_request_far_larger_than_one_canonical_document_still_has_a_digest()
    {
        string big = new('x', 600_000);
        ModelRequest request = Request(new UserMessage(big), new ToolResultMessage("c1", big, IsError: false), new ToolResultMessage("c2", big, IsError: false));

        Assert.True(ModelCodec.EncodeSummary(request).Length < 1_024);
        Assert.NotEqual(Sha256Digest.Zero, ModelCodec.RequestDigest(request));
        CanonicalJsonException tooLarge = Assert.Throws<CanonicalJsonException>(() => ModelCodec.RequestDigest(Request(new UserMessage(new string('x', CanonicalJson.MaxInputBytes)))));
        Assert.Equal(CanonicalJsonRejection.TooLarge, tooLarge.Rejection);
    }

    [Fact]
    public void A_response_round_trips_through_its_stored_form_with_every_kind_of_event()
    {
        ModelEvent[] events =
        [
            new ThinkingDelta("let me see"),
            new TextDelta("Reading."),
            new ToolCallStart("call_1", "read"),
            new ToolCallArgsDelta("call_1", "{\"path\":"),
            new ToolCallArgsDelta("call_1", "\"a.txt\"}"),
            new ToolCallEnd("call_1"),
            new Usage(Input: 120, Output: 14),
            new Stop(StopReason.ToolUse),
        ];

        byte[] stored = ModelCodec.EncodeEvents(events);
        ModelEvent[] plain = [new ThinkingDelta("let me see"), new ToolCallStart("call_1", "read"), new ToolCallArgsDelta("call_1", "[1,2]"), new ToolCallEnd("call_1"), new Usage(120, 14), new Stop(StopReason.ToolUse)];

        Assert.Equal(events, ModelCodec.DecodeEvents(stored));
        Assert.Equal(
            """[{"event":"thinking-delta","text":"let me see"},{"event":"tool-call-start","id":"call_1","name":"read"},{"event":"tool-call-args-delta","id":"call_1","delta":"[1,2]"},{"event":"tool-call-end","id":"call_1"},{"event":"usage","input":120,"output":14},{"event":"stop","reason":"ToolUse"}]""",
            Text(ModelCodec.EncodeEvents(plain)));
        Assert.Equal(new Error(ErrorClass.Transient, "AG1-PRV-001"), ModelCodec.DecodeEvent(Json("""{"event":"error","class":"Transient","code":"AG1-PRV-001"}""")));
    }

    [Fact]
    public void The_forms_of_plan_revision_62_write_their_new_members_only_when_set_and_round_trip()
    {
        // C1: a thinking block without a signature, and usage with nothing cached, keep the bytes they had before.
        var assistant = new AssistantMessage([new ThinkingBlock("hm", "sig-1"), new ThinkingBlock("hm"), new OpaqueBlock("""{"type":"redacted_thinking","data":"x"}""")]);
        byte[] stored = ModelCodec.EncodeMessage(assistant);

        Assert.Equal(
            """{"blocks":[{"signature":"sig-1","text":"hm","type":"thinking"},{"text":"hm","type":"thinking"},{"json":"{\"type\":\"redacted_thinking\",\"data\":\"x\"}","type":"opaque"}],"role":"assistant"}""",
            Text(stored));
        Assert.Equal(assistant.Blocks, ((AssistantMessage)ModelCodec.DecodeMessage(stored)).Blocks);

        ModelEvent[] events = [new Usage(9, 0), new Usage(2_048, 3, CachedInput: 1_800), new ThinkingSignature("sig-1"), new OpaqueContent("{}"), new OpaqueContent("""{"type":"fallback"}""", Boundary: true)];
        byte[] written = ModelCodec.EncodeEvents(events);

        Assert.Equal(
            """[{"event":"usage","input":9,"output":0},{"event":"usage","input":2048,"output":3,"cachedInput":1800},{"event":"thinking-signature","signature":"sig-1"},{"event":"opaque","json":"{}"},{"event":"opaque","json":"{\u0022type\u0022:\u0022fallback\u0022}","boundary":true}]""",
            Text(written));
        Assert.Equal(events, ModelCodec.DecodeEvents(written));
    }

    [Fact]
    public void A_timing_is_stored_as_its_four_whole_figures_and_its_rate_is_derived_not_written()
    {
        // Plan revision 75, C18: the server's own figures, in whole microseconds.
        ModelEvent[] events = [new Timing(7_252, 18_530_290, 285, 6_336_020), new Timing(0, 0, 0, 0)];
        byte[] written = ModelCodec.EncodeEvents(events);

        Assert.Equal(
            """[{"event":"timing","promptTokens":7252,"promptMicros":18530290,"generated":285,"generatedMicros":6336020},{"event":"timing","promptTokens":0,"promptMicros":0,"generated":0,"generatedMicros":0}]""",
            Text(written));
        Assert.Equal(events, ModelCodec.DecodeEvents(written));
        Assert.Equal((44.98, 0.0), (Math.Round(((Timing)events[0]).TokensPerSecond, 2), ((Timing)events[1]).TokensPerSecond));
    }

    [Theory]
    [InlineData("""{"text":"late discriminator","event":"text-delta"}""")]
    [InlineData("""{"reason":"EndTurn","event":"stop"}""")]
    public void The_kind_of_an_event_may_stand_anywhere_in_its_object(string json)
    {
        Assert.NotNull(ModelCodec.DecodeEvent(Json(json)));
    }

    [Theory]
    [InlineData("""{"event":"text-delta"}""")]
    [InlineData("""{"event":"text-delta","text":null}""")]
    [InlineData("""{"event":"text-delta","text":"x","extra":1}""")]
    [InlineData("""{"event":"telepathy","text":"x"}""")]
    [InlineData("""{"text":"x"}""")]
    [InlineData("""{"event":"stop","reason":"endturn"}""")]
    [InlineData("""{"event":"stop","reason":1}""")]
    [InlineData("""{"event":"usage","input":"many","output":1}""")]
    [InlineData("""{"event":"error","class":"Fatal","code":"x"}""")]
    [InlineData("""[]""")]
    [InlineData("""null""")]
    public void An_event_that_is_not_well_formed_is_rejected(string json)
    {
        MalformedValueException error = Assert.Throws<MalformedValueException>(() => ModelCodec.DecodeEvent(Json(json)));

        Assert.Equal(ErrorCodes.TextMalformed, error.Code);
        Assert.Throws<MalformedValueException>(() => ModelCodec.DecodeEvents(Encoding.UTF8.GetBytes($"[{json}]")));
    }

    [Fact]
    public void A_response_that_is_not_an_array_of_events_is_rejected()
    {
        Assert.Throws<MalformedValueException>(() => ModelCodec.DecodeEvents("null"u8));
        Assert.Throws<MalformedValueException>(() => ModelCodec.DecodeEvents("{}"u8));
        Assert.Throws<MalformedValueException>(() => ModelCodec.DecodeEvents("[{\"event\":\"stop\",\"reason\":\"EndTurn\"}"u8));
        Assert.Empty(ModelCodec.DecodeEvents("[]"u8));
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static string Text(byte[] utf8) => Encoding.UTF8.GetString(utf8);
}
