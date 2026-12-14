using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Providers.Gemini;
using Ag1.Providers.Sse;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Providers.Tests.Gemini;

/// <summary>
/// The Gemini response (native adapters of 2026-12-03), from streams written to the shapes Google's documentation of 2026-12-03
/// gives, never from a live answer: text, thought summaries, signatures and calls in the order they came, however the bytes are
/// split; parallel calls with given and made ids; each finish reason's stop or error; a blocked prompt; an error chunk mid-stream;
/// a stream cut anywhere before its finish; usage from cumulative figures with cached and thought tokens.
/// </summary>
public sealed class StreamTests
{
    private const string Id1 = "gemini-call-0000000000000000-1";
    private const string Id2 = "gemini-call-0000000000000000-2";

    private const string Plain =
        "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Hel\"}],\"role\":\"model\"},\"index\":0}],\"usageMetadata\":{\"promptTokenCount\":10,\"totalTokenCount\":10},\"modelVersion\":\"gemini-3-pro-preview\"}\r\n\r\n"
        + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"lo, \"}],\"role\":\"model\"},\"index\":0}],\"usageMetadata\":{\"promptTokenCount\":10,\"candidatesTokenCount\":2,\"totalTokenCount\":12}}\r\n\r\n"
        + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"world.\"}],\"role\":\"model\"},\"finishReason\":\"STOP\",\"index\":0}],\"usageMetadata\":{\"promptTokenCount\":10,\"candidatesTokenCount\":4,\"totalTokenCount\":14}}\r\n\r\n";

    private const string Text = "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"x\"}],\"role\":\"model\"}}]}\r\n\r\n";

    private static readonly ModelRequest Request = new("s", [new UserMessage("tail")], [], 1_000, ModelEffort.None);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(23)]
    public async Task Plain_text_over_several_chunks_maps_the_same_however_the_bytes_are_split(int chunk)
    {
        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Plain), () => chunk));

        Assert.Equal(
            [new TextDelta("Hel"), new Usage(10, 0), new TextDelta("lo, "), new Usage(0, 2), new TextDelta("world."), new Usage(0, 2), new Stop(StopReason.EndTurn)],
            events);
    }

    [Fact]
    public async Task A_thought_summary_then_a_signed_call_gives_reasoning_the_signature_before_the_call_and_a_made_id()
    {
        string body =
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"I should list the folder.\",\"thought\":true}],\"role\":\"model\"}}]}\r\n\r\n"
            + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"functionCall\":{\"name\":\"ls\",\"args\":{\"path\":\".\"}},\"thoughtSignature\":\"c2lnLTE=\"}],\"role\":\"model\"},\"finishReason\":\"STOP\"}],"
            + "\"usageMetadata\":{\"promptTokenCount\":50,\"candidatesTokenCount\":8,\"thoughtsTokenCount\":20,\"totalTokenCount\":78}}\r\n\r\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)));

        Assert.Equal(
            [
                new ThinkingDelta("I should list the folder."), new OpaqueContent("{\"thoughtSignature\":\"c2lnLTE=\"}"),
                new ToolCallStart(Id1, "ls"), new ToolCallArgsDelta(Id1, "{\"path\":\".\"}"), new ToolCallEnd(Id1),
                new Usage(50, 28, Reasoning: 20), new Stop(StopReason.ToolUse),
            ],
            events);
    }

    [Fact]
    public async Task Parallel_calls_keep_the_ids_gemini_gave_and_get_unique_ones_where_it_gave_none()
    {
        string body =
            "data: {\"candidates\":[{\"content\":{\"parts\":["
            + "{\"functionCall\":{\"id\":\"fc-a\",\"name\":\"read\",\"args\":{\"path\":\"a.txt\"}},\"thoughtSignature\":\"c2ln\"},"
            + "{\"functionCall\":{\"id\":\"fc-b\",\"name\":\"read\",\"args\":{\"path\":\"b.txt\"}}}],\"role\":\"model\"}}]}\r\n\r\n"
            + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"functionCall\":{\"name\":\"ls\",\"args\":{}}},{\"functionCall\":{\"name\":\"ls\"}},{\"text\":\"\",\"thoughtSignature\":\"dGFpbA==\"}],\"role\":\"model\"},\"finishReason\":\"STOP\"}]}\r\n\r\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)));

        Assert.Equal(
            [
                new OpaqueContent("{\"thoughtSignature\":\"c2ln\"}"),
                new ToolCallStart("fc-a", "read"), new ToolCallArgsDelta("fc-a", "{\"path\":\"a.txt\"}"), new ToolCallEnd("fc-a"),
                new ToolCallStart("fc-b", "read"), new ToolCallArgsDelta("fc-b", "{\"path\":\"b.txt\"}"), new ToolCallEnd("fc-b"),
                new ToolCallStart(Id1, "ls"), new ToolCallEnd(Id1),
                new ToolCallStart(Id2, "ls"), new ToolCallEnd(Id2),
                new OpaqueContent("{\"thoughtSignature\":\"dGFpbA==\"}"),
                new Stop(StopReason.ToolUse),
            ],
            events);

        // Each response draws a fresh nonce, so two answers' made ids never meet in one session.
        var random = new CountingRandom();
        List<ModelEvent> first = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)), random: random);
        List<ModelEvent> second = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)), random: random);
        string[] made = [.. first.Concat(second).OfType<ToolCallStart>().Select(static start => start.Id).Where(static id => id.StartsWith(GeminiRequest.MintedIdPrefix, StringComparison.Ordinal))];
        Assert.Equal(4, made.Length);
        Assert.Equal(4, made.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("MAX_TOKENS", StopReason.MaxTokens)]
    [InlineData("SAFETY", StopReason.Refusal)]
    [InlineData("RECITATION", StopReason.Refusal)]
    [InlineData("LANGUAGE", StopReason.Refusal)]
    [InlineData("BLOCKLIST", StopReason.Refusal)]
    [InlineData("PROHIBITED_CONTENT", StopReason.Refusal)]
    [InlineData("SPII", StopReason.Refusal)]
    [InlineData("IMAGE_SAFETY", StopReason.Refusal)]
    [InlineData("IMAGE_PROHIBITED_CONTENT", StopReason.Refusal)]
    [InlineData("IMAGE_RECITATION", StopReason.Refusal)]
    [InlineData("IMAGE_OTHER", StopReason.Refusal)]
    [InlineData("STOP", StopReason.EndTurn)]
    public async Task Each_finish_reason_gives_its_stop_when_the_stream_ends(string reason, StopReason stop)
    {
        string finish = "data: {\"candidates\":[{\"finishReason\":\"" + reason + "\",\"index\":0,\"safetyRatings\":[]}]}\r\n\r\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Text + finish)));

        Assert.Equal([new TextDelta("x"), new Stop(stop)], events);
    }

    [Fact]
    public async Task A_blocked_prompt_is_a_refusal()
    {
        string body = "data: {\"promptFeedback\":{\"blockReason\":\"SAFETY\",\"safetyRatings\":[]},\"usageMetadata\":{\"promptTokenCount\":7,\"totalTokenCount\":7}}\r\n\r\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)));

        Assert.Equal([new Usage(7, 0), new Stop(StopReason.Refusal)], events);
    }

    [Theory]
    [InlineData("MALFORMED_FUNCTION_CALL", "Gemini stopped because the model wrote a tool call that was not valid.")]
    [InlineData("UNEXPECTED_TOOL_CALL", "Gemini stopped because the model called a tool it was not offered.")]
    [InlineData("TOO_MANY_TOOL_CALLS", "Gemini stopped because the model made too many tool calls in one answer.")]
    [InlineData("MISSING_THOUGHT_SIGNATURE", "Gemini stopped because the conversation sent back lacked a signature it needs for the model's earlier reasoning.")]
    [InlineData("MALFORMED_RESPONSE", "Gemini stopped because the model's answer was not well formed.")]
    public async Task A_finish_reason_that_says_the_output_went_wrong_is_one_malformed_error_in_words(string reason, string words)
    {
        string finish = "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Let me\"}],\"role\":\"model\"},\"finishReason\":\"" + reason + "\"}],\"usageMetadata\":{\"promptTokenCount\":3}}\r\n\r\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(finish + Text)));

        Assert.Equal([new TextDelta("Let me"), new Error(ErrorClass.External, "AG1-PRV-002", Message: words)], events);
    }

    [Theory]
    [InlineData(503, "UNAVAILABLE", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(429, "RESOURCE_EXHAUSTED", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(400, "INVALID_ARGUMENT", "AG1-PRV-019", ErrorClass.External)]
    [InlineData(403, "PERMISSION_DENIED", "AG1-PRV-020", ErrorClass.External)]
    public async Task An_error_chunk_after_text_is_one_error_classified_by_its_code_with_its_message(int code, string status, string expected, ErrorClass errorClass)
    {
        string error = "data: {\"error\":{\"code\":" + code + ",\"message\":\"The model is overloaded. Please try again later.\",\"status\":\"" + status + "\"}}\r\n\r\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Text + error + Text)));

        Assert.Equal([new TextDelta("x"), new Error(errorClass, expected, Message: "The model is overloaded. Please try again later.")], events);
    }

    [Theory]
    [InlineData(429, """{"error":{"code":429,"message":"Resource has been exhausted (e.g. check quota).","status":"RESOURCE_EXHAUSTED"}}""", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(400, """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT"}}""", "AG1-PRV-019", ErrorClass.External)]
    [InlineData(403, """{"error":{"code":403,"message":"Permission denied.","status":"PERMISSION_DENIED"}}""", "AG1-PRV-020", ErrorClass.External)]
    [InlineData(500, """{"error":{"code":500,"message":"Internal error.","status":"INTERNAL"}}""", "AG1-PRV-017", ErrorClass.Transient)]
    public async Task A_failed_response_is_one_error_classified_by_its_status_with_its_message(int status, string body, string code, ErrorClass errorClass)
    {
        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body), status: status, contentType: "application/json"));

        Error error = Assert.IsType<Error>(Assert.Single(events));
        Assert.Equal((code, errorClass), (error.Code, error.Class));
        Assert.NotNull(error.Message);
        Assert.Contains(error.Message, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stream_cut_anywhere_before_its_finish_chunk_is_whole_ends_with_one_truncation_error_and_no_stop()
    {
        byte[] whole = Encoding.UTF8.GetBytes(Plain);
        int finish = Plain.LastIndexOf("\r\n\r\n", StringComparison.Ordinal);
        for (int cut = 0; cut <= finish + 2; cut++)
        {
            List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(whole[..cut]));

            Assert.Single(events.OfType<Error>());
            Assert.Equal(new Error(ErrorClass.External, "AG1-PRV-010"), events[^1]);
            Assert.Empty(events.OfType<Stop>());
        }
    }

    [Fact]
    public async Task Usage_counts_cached_and_tool_prompt_tokens_as_input_and_thoughts_as_output_and_reasoning()
    {
        string body =
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Hm.\",\"thought\":true}],\"role\":\"model\"}}],\"usageMetadata\":{\"promptTokenCount\":100,\"cachedContentTokenCount\":60,\"toolUsePromptTokenCount\":5,\"totalTokenCount\":105}}\r\n\r\n"
            + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"An\"}],\"role\":\"model\"}}],\"usageMetadata\":{\"promptTokenCount\":100,\"cachedContentTokenCount\":60,\"toolUsePromptTokenCount\":5,\"candidatesTokenCount\":3,\"thoughtsTokenCount\":10,\"totalTokenCount\":118}}\r\n\r\n"
            + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"swer.\"}],\"role\":\"model\"},\"finishReason\":\"STOP\"}],\"usageMetadata\":{\"promptTokenCount\":100,\"cachedContentTokenCount\":60,\"candidatesTokenCount\":7,\"thoughtsTokenCount\":10,\"totalTokenCount\":122}}\r\n\r\n"
            + "data: {\"usageMetadata\":{\"promptTokenCount\":100,\"cachedContentTokenCount\":60,\"candidatesTokenCount\":7,\"thoughtsTokenCount\":10}}\r\n\r\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)));

        Assert.Equal(
            [
                new ThinkingDelta("Hm."), new Usage(105, 0, 60),
                new TextDelta("An"), new Usage(0, 13, Reasoning: 10),
                new TextDelta("swer."), new Usage(0, 4),
                new Stop(StopReason.EndTurn),
            ],
            events);
    }

    [Theory]
    [InlineData("data: not json\r\n\r\n")]
    [InlineData("data: [1]\r\n\r\n")]
    [InlineData("data: {\"candidates\":{}}\r\n\r\n")]
    [InlineData("data: {\"candidates\":[1]}\r\n\r\n")]
    [InlineData("data: {\"candidates\":[{\"content\":[]}]}\r\n\r\n")]
    [InlineData("data: {\"candidates\":[{\"content\":{\"parts\":{}}}]}\r\n\r\n")]
    [InlineData("data: {\"candidates\":[{\"content\":{\"parts\":[1]}}]}\r\n\r\n")]
    [InlineData("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":5}]}}]}\r\n\r\n")]
    [InlineData("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"y\",\"thought\":\"yes\"}]}}]}\r\n\r\n")]
    [InlineData("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"y\",\"thoughtSignature\":5}]}}]}\r\n\r\n")]
    [InlineData("data: {\"candidates\":[{\"content\":{\"parts\":[{\"functionCall\":{\"args\":{}}}]}}]}\r\n\r\n")]
    [InlineData("data: {\"candidates\":[{\"content\":{\"parts\":[{\"functionCall\":{\"name\":\"ls\",\"args\":\"{}\"}}]}}]}\r\n\r\n")]
    [InlineData("data: {\"candidates\":[{\"content\":{\"parts\":[{\"functionCall\":\"ls\"}]}}]}\r\n\r\n")]
    [InlineData("data: {\"candidates\":[{\"finishReason\":5}]}\r\n\r\n")]
    [InlineData("data: {\"candidates\":[{\"finishReason\":\"STOP\"}]}\r\n\r\ndata: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"late\"}]}}]}\r\n\r\n")]
    [InlineData("data: {\"usageMetadata\":{\"promptTokenCount\":10,\"candidatesTokenCount\":5}}\r\n\r\ndata: {\"usageMetadata\":{\"promptTokenCount\":10,\"candidatesTokenCount\":4}}\r\n\r\n")]
    [InlineData("data: {\"usageMetadata\":{\"promptTokenCount\":10,\"thoughtsTokenCount\":5}}\r\n\r\ndata: {\"usageMetadata\":{\"promptTokenCount\":10,\"thoughtsTokenCount\":4}}\r\n\r\n")]
    [InlineData("data: {\"usageMetadata\":{\"promptTokenCount\":\"10\"}}\r\n\r\n")]
    [InlineData("data: {\"usageMetadata\":{\"promptTokenCount\":-1}}\r\n\r\n")]
    [InlineData("data: {\"usageMetadata\":{\"candidatesTokenCount\":99999999999}}\r\n\r\n")]
    [InlineData("data: {\"usageMetadata\":[]}\r\n\r\n")]
    [InlineData("data: {\"promptFeedback\":[]}\r\n\r\n")]
    public async Task A_chunk_that_does_not_fit_is_one_malformed_error_and_nothing_after_it(string after)
    {
        string finish = "data: {\"candidates\":[{\"finishReason\":\"STOP\"}]}\r\n\r\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Text + after + finish)));

        Assert.Equal(new Error(ErrorClass.External, "AG1-PRV-002"), events[^1]);
        Assert.Single(events.OfType<Error>());
        Assert.Empty(events.OfType<Stop>());
    }

    [Fact]
    public async Task Named_events_other_candidates_unknown_parts_and_unknown_reasons_are_ignored_and_counted_and_the_answer_is_kept()
    {
        string body =
            "event: keepalive\r\ndata: {}\r\n\r\n"
            + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"x\"},{\"executableCode\":{\"code\":\"1\"}}]}},{\"content\":{\"parts\":[{\"text\":\"second\"}]}}]}\r\n\r\n"
            + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"\"}]},\"finishReason\":\"SOMETHING_NEW\"}]}\r\n\r\n"
            + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"\"}]},\"finishReason\":\"STOP\"}]}\r\n\r\n";

        var events = new List<ModelEvent>();
        await using var reader = new ProviderStream(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)), GeminiRequest.Build(Request, RequestTests.Profile), new GeminiEvents("n"), RequestTests.Profile, new FakeTimeProvider(), Ct);
        while (await reader.NextAsync() is { } next)
        {
            // The digest of the body that left is the first event of every answer; the tests of the answer itself leave it aside (V15).
            if (next is not RequestSent)
            {
                events.Add(next);
            }
        }

        Assert.Equal([new TextDelta("x"), new Stop(StopReason.EndTurn)], events);
        Assert.Equal(4, reader.Ignored);
    }

    [Fact]
    public async Task An_image_the_model_made_in_an_inline_data_part_is_its_image_output_in_its_place_and_a_thoughts_is_not()
    {
        // The shape of an image model's answer in Google's documentation of 2026-12-05: a part with inlineData { mimeType, data }.
        string body =
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Here is the cat:\"},{\"inlineData\":{\"mimeType\":\"image/png\",\"data\":\"iVBORw0KGgo=\"}}],\"role\":\"model\"}}]}\r\n\r\n"
            + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"inlineData\":{\"mimeType\":\"image/png\",\"data\":\"AAAA\"},\"thought\":true},{\"text\":\" done.\"}],\"role\":\"model\"},\"finishReason\":\"STOP\"}]}\r\n\r\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)));

        Assert.Equal([new TextDelta("Here is the cat:"), new ImageOutput("image/png", "iVBORw0KGgo="), new TextDelta(" done."), new Stop(StopReason.EndTurn)], events);
    }

    [Theory]
    [InlineData("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"x\"}]}}]}", true)]
    [InlineData("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"x\",\"thought\":true}]}}]}", true)]
    [InlineData("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"\",\"thoughtSignature\":\"c2ln\"}]}}]}", true)]
    [InlineData("{\"candidates\":[{\"content\":{\"parts\":[{\"functionCall\":{\"name\":\"ls\"}}]}}]}", true)]
    [InlineData("{\"candidates\":[{\"content\":{\"parts\":[{\"inlineData\":{\"mimeType\":\"image/jpeg\",\"data\":\"AAAA\"}}]}}]}", true)]
    [InlineData("{\"candidates\":[{\"finishReason\":\"STOP\"}]}", true)]
    [InlineData("{\"promptFeedback\":{\"blockReason\":\"OTHER\"}}", true)]
    [InlineData("{\"error\":{\"code\":500}}", true)]
    [InlineData("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"\"}],\"role\":\"model\"}}]}", false)]
    [InlineData("{\"usageMetadata\":{\"promptTokenCount\":3}}", false)]
    [InlineData("{\"promptFeedback\":{\"safetyRatings\":[]}}", false)]
    [InlineData("{}", false)]
    public void Content_begins_with_text_reasoning_a_signature_a_call_a_finish_a_block_or_an_error_and_with_nothing_else(string data, bool began)
    {
        var events = new GeminiEvents("n");

        events.Map(new SseEvent("message", data), []);

        Assert.Equal(began, events.Began);
    }

    [Fact]
    public void The_mapper_gives_one_error_at_most_and_maps_nothing_once_it_has_ended()
    {
        var events = new GeminiEvents("n");
        var output = new List<ModelEvent>();
        events.Map(new SseEvent("message", "{\"candidates\":[{\"finishReason\":\"STOP\"}]}"), output);
        events.End(output);
        events.End(output);
        events.Fail(output, ErrorCodes.ProviderTransient);
        events.Map(new SseEvent("message", "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"x\"}]}}]}"), output);

        Assert.Equal([new Stop(StopReason.EndTurn)], output);
        Assert.True(events.Ended);
        Assert.Throws<ArgumentException>(() => new GeminiEvents(string.Empty));
    }

    [Fact]
    public void A_profile_of_another_protocol_or_an_invalid_one_and_a_trailing_answer_are_refused_before_anything_is_sent()
    {
        var egress = ScriptedEgress.Serving([]);
        var provider = new GeminiProvider(egress, new FakeTimeProvider());
        var prefill = new ModelRequest("s", [new UserMessage("Hi."), new AssistantMessage([new TextBlock("Sure")])], [], 10, ModelEffort.None);

        Assert.Equal(ErrorCodes.ProviderProfileInvalid, Assert.Throws<Ag1Exception>(() => provider.StreamAsync(Request, ProviderProfile.AnthropicDefault, Ct)).Code);
        Assert.Equal(ErrorCodes.ProviderProfileInvalid, Assert.Throws<Ag1Exception>(() => provider.StreamAsync(Request, RequestTests.Profile with { Model = string.Empty }, Ct)).Code);
        Assert.Equal(ErrorCodes.ProviderRequestInvalid, Assert.Throws<Ag1Exception>(() => provider.StreamAsync(prefill, RequestTests.Profile, Ct)).Code);
        Assert.Empty(egress.Sent);
        Assert.Throws<ArgumentNullException>(() => new GeminiProvider(null!, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new GeminiProvider(egress, null!));
    }

    [Fact]
    public async Task The_provider_sends_the_built_request_and_streams_the_answer()
    {
        var egress = ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Plain));

        List<ModelEvent> events = await CollectAsync(egress);

        Assert.Equal(7, events.Count);
        EgressRequest sent = Assert.Single(egress.Sent);
        Assert.Equal(GeminiRequest.Body(Request, RequestTests.Profile), sent.Body!.Value.ToArray());
        Assert.Equal(GeminiRequest.Endpoint(RequestTests.Profile), sent.Uri);
    }

    private static async Task<List<ModelEvent>> CollectAsync(ScriptedEgress egress, IRandomSource? random = null)
    {
        var provider = new GeminiProvider(egress, new FakeTimeProvider(), random ?? new ZeroRandom());
        var events = new List<ModelEvent>();
        await foreach (ModelEvent one in provider.StreamAsync(Request, RequestTests.Profile, Ct))
        {
            // The digest of the body that left is the first event of every answer; the tests of the answer itself leave it aside (V15).
            if (one is not RequestSent)
            {
                events.Add(one);
            }
        }

        return events;
    }

    /// <summary>Randomness that is all zeros, so that the ids made for calls are known.</summary>
    private sealed class ZeroRandom : IRandomSource
    {
        public void Fill(Span<byte> destination) => destination.Clear();
    }

    /// <summary>Randomness that differs at each draw.</summary>
    private sealed class CountingRandom : IRandomSource
    {
        private byte _next;

        public void Fill(Span<byte> destination) => destination.Fill(++_next);
    }
}
