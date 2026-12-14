using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Providers.OpenAiResponses;
using Ag1.Providers.Sse;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Providers.Tests.OpenAiResponses;

/// <summary>
/// The OpenAI Responses answer (native adapters of 2026-12-03): streams written from the shapes of OpenAI's streaming reference of
/// 2026-12-03, never checked against the live API, mapped to neutral events however their bytes are chunked; reasoning summaries as
/// thinking and the finished reasoning item as an opaque block; calls by their item; the stop from how the answer ended; usage with
/// its cache reads, cache writes and reasoning; one error for a failure, a truncated stream or anything malformed, and nothing after it.
/// </summary>
public sealed class StreamTests
{
    private const string Created = """{"type":"response.created","response":{"id":"resp_1","object":"response","status":"in_progress","output":[],"usage":null},"sequence_number":0}""";
    private const string Message = """{"type":"response.output_item.added","output_index":0,"item":{"id":"msg_1","status":"in_progress","type":"message","role":"assistant","content":[]},"sequence_number":1}""";
    private const string MessageDone = """{"type":"response.output_item.done","output_index":0,"item":{"id":"msg_1","status":"completed","type":"message","role":"assistant","content":[]},"sequence_number":9}""";
    private const string Usage = """{"input_tokens":12,"input_tokens_details":{"cached_tokens":0,"cache_write_tokens":0},"output_tokens":3,"output_tokens_details":{"reasoning_tokens":0},"total_tokens":15}""";
    private const string ReasoningDone = """{"id":"rs_1","type":"reasoning","summary":[{"type":"summary_text","text":"Look first."},{"type":"summary_text","text":"Then act."}],"encrypted_content":"gAAAAB+/x=="}""";

    private static readonly ModelRequest Request = new("s", [new UserMessage("Hi.")], [], 1_000, ModelEffort.None);
    private static readonly ProviderProfile OpenAi = new("openai", ProviderProtocol.OpenAiResponses, new Uri("https://api.openai.com/v1"), "gpt-6.2-astra", 400_000, 128_000, SecretRef: "openai");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<int> Chunkings() => [1, 3, 7, 64, int.MaxValue];

    [Fact]
    public async Task Plain_text_streams_as_text_then_the_usage_and_the_end_of_the_turn()
    {
        string body = Stream(
            Created,
            """{"type":"response.in_progress","response":{"id":"resp_1","status":"in_progress"},"sequence_number":1}""",
            Message,
            """{"type":"response.content_part.added","item_id":"msg_1","output_index":0,"content_index":0,"part":{"type":"output_text","text":"","annotations":[]},"sequence_number":2}""",
            Text("Hel"),
            Text("lo."),
            """{"type":"response.output_text.done","item_id":"msg_1","output_index":0,"content_index":0,"text":"Hello.","sequence_number":5,"logprobs":[]}""",
            """{"type":"response.content_part.done","item_id":"msg_1","output_index":0,"content_index":0,"part":{"type":"output_text","text":"Hello.","annotations":[]},"sequence_number":6}""",
            MessageDone,
            Completed(Usage));

        (List<ModelEvent> events, int ignored) = await ReadAsync(body);

        Assert.Equal([new TextDelta("Hel"), new TextDelta("lo."), new Usage(12, 3), new Stop(StopReason.EndTurn)], events);
        Assert.Equal(0, ignored);
    }

    [Theory]
    [MemberData(nameof(Chunkings))]
    public async Task Reasoning_and_a_call_whose_arguments_arrive_in_many_pieces_map_the_same_however_the_bytes_are_split(int chunk)
    {
        const string Arguments = """{"path":"src/a.txt","limit":40}""";
        var deltas = new List<string>();
        for (int at = 0; at < Arguments.Length; at += 3)
        {
            deltas.Add("{\"type\":\"response.function_call_arguments.delta\",\"item_id\":\"fc_1\",\"output_index\":1,\"delta\":\"" + Escaped(Arguments.Substring(at, Math.Min(3, Arguments.Length - at))) + "\",\"sequence_number\":" + (20 + at) + "}");
        }

        string body = Stream(
        [
            Created,
            """{"type":"response.output_item.added","output_index":0,"item":{"id":"rs_1","type":"reasoning","summary":[]},"sequence_number":1}""",
            """{"type":"response.reasoning_summary_part.added","item_id":"rs_1","output_index":0,"summary_index":0,"part":{"type":"summary_text","text":""},"sequence_number":2}""",
            """{"type":"response.reasoning_summary_text.delta","item_id":"rs_1","output_index":0,"summary_index":0,"delta":"Look ","sequence_number":3}""",
            """{"type":"response.reasoning_summary_text.delta","item_id":"rs_1","output_index":0,"summary_index":0,"delta":"first.","sequence_number":4}""",
            """{"type":"response.reasoning_summary_text.done","item_id":"rs_1","output_index":0,"summary_index":0,"text":"Look first.","sequence_number":5}""",
            """{"type":"response.reasoning_summary_part.done","item_id":"rs_1","output_index":0,"summary_index":0,"part":{"type":"summary_text","text":"Look first."},"sequence_number":6}""",
            """{"type":"response.reasoning_summary_part.added","item_id":"rs_1","output_index":0,"summary_index":1,"part":{"type":"summary_text","text":""},"sequence_number":7}""",
            """{"type":"response.reasoning_summary_text.delta","item_id":"rs_1","output_index":0,"summary_index":1,"delta":"Then act.","sequence_number":8}""",
            """{"type":"response.output_item.done","output_index":0,"item":""" + ReasoningDone + ""","sequence_number":9}""",
            """{"type":"response.output_item.added","output_index":1,"item":{"id":"fc_1","type":"function_call","status":"in_progress","arguments":"","call_id":"call_1","name":"read"},"sequence_number":10}""",
            .. deltas,
            """{"type":"response.function_call_arguments.done","item_id":"fc_1","output_index":1,"arguments":"{\"path\":\"src/a.txt\",\"limit\":40}","sequence_number":90}""",
            """{"type":"response.output_item.done","output_index":1,"item":{"id":"fc_1","type":"function_call","status":"completed","arguments":"{\"path\":\"src/a.txt\",\"limit\":40}","call_id":"call_1","name":"read"},"sequence_number":91}""",
            Completed(Usage),
        ]);

        (List<ModelEvent> events, int ignored) = await ReadAsync(body, () => chunk);

        List<ModelEvent> expected =
        [
            new ThinkingDelta("Look "), new ThinkingDelta("first."), new ThinkingDelta("\n\n"), new ThinkingDelta("Then act."),
            new OpaqueContent(ReasoningDone),
            new ToolCallStart("call_1", "read"),
        ];
        for (int at = 0; at < Arguments.Length; at += 3)
        {
            expected.Add(new ToolCallArgsDelta("call_1", Arguments.Substring(at, Math.Min(3, Arguments.Length - at))));
        }

        expected.AddRange([new ToolCallEnd("call_1"), new Usage(12, 3), new Stop(StopReason.ToolUse)]);
        Assert.Equal(expected, events);
        Assert.Equal(0, ignored);
    }

    [Fact]
    public async Task Two_calls_are_told_apart_by_their_item_and_one_that_streamed_no_arguments_takes_them_from_its_finished_item()
    {
        string body = Stream(
            Created,
            Call(0, "fc_a", "call_a", "ls"),
            Call(1, "fc_b", "call_b", "read"),
            """{"type":"response.function_call_arguments.delta","item_id":"fc_b","output_index":1,"delta":"{\"path\":","sequence_number":3}""",
            """{"type":"response.function_call_arguments.delta","item_id":"fc_b","output_index":1,"delta":"\"b\"}","sequence_number":4}""",
            CallDone(0, "fc_a", "call_a", "ls", """{\"dir\":\".\"}"""),
            CallDone(1, "fc_b", "call_b", "read", """{\"path\":\"b\"}"""),
            Completed(Usage));

        (List<ModelEvent> events, _) = await ReadAsync(body);

        Assert.Equal(
            [
                new ToolCallStart("call_a", "ls"), new ToolCallStart("call_b", "read"),
                new ToolCallArgsDelta("call_b", "{\"path\":"), new ToolCallArgsDelta("call_b", "\"b\"}"),
                new ToolCallArgsDelta("call_a", "{\"dir\":\".\"}"), new ToolCallEnd("call_a"), new ToolCallEnd("call_b"),
                new Usage(12, 3), new Stop(StopReason.ToolUse),
            ],
            events);
    }

    [Fact]
    public async Task A_refusal_is_shown_as_its_words_and_stops_as_a_refusal()
    {
        string body = Stream(
            Created,
            Message,
            """{"type":"response.content_part.added","item_id":"msg_1","output_index":0,"content_index":0,"part":{"type":"refusal","refusal":""},"sequence_number":2}""",
            """{"type":"response.refusal.delta","item_id":"msg_1","output_index":0,"content_index":0,"delta":"I can't ","sequence_number":3}""",
            """{"type":"response.refusal.delta","item_id":"msg_1","output_index":0,"content_index":0,"delta":"help with that.","sequence_number":4}""",
            """{"type":"response.refusal.done","item_id":"msg_1","output_index":0,"content_index":0,"refusal":"I can't help with that.","sequence_number":5}""",
            MessageDone,
            Completed(Usage));

        (List<ModelEvent> events, _) = await ReadAsync(body);

        Assert.Equal([new TextDelta("I can't "), new TextDelta("help with that."), new Usage(12, 3), new Stop(StopReason.Refusal)], events);
    }

    [Theory]
    [InlineData("""{"reason":"max_output_tokens"}""", StopReason.MaxTokens, 0)]
    [InlineData("""{"reason":"content_filter"}""", StopReason.Refusal, 0)]
    [InlineData("""{"reason":"steered"}""", StopReason.EndTurn, 1)]
    [InlineData("null", StopReason.EndTurn, 1)]
    public async Task An_incomplete_answer_stops_by_its_reason_and_one_not_known_never_discards_the_answer(string details, StopReason reason, int ignored)
    {
        string body = Stream(Created, Message, Text("Long"), Incomplete(details, Usage));

        (List<ModelEvent> events, int counted) = await ReadAsync(body);

        Assert.Equal([new TextDelta("Long"), new Usage(12, 3), new Stop(reason)], events);
        Assert.Equal(ignored, counted);
    }

    [Fact]
    public async Task An_answer_cut_at_its_output_limit_inside_a_call_ends_the_call_where_it_stopped()
    {
        string body = Stream(
            Created,
            Call(0, "fc_a", "call_a", "read"),
            """{"type":"response.function_call_arguments.delta","item_id":"fc_a","output_index":0,"delta":"{\"pa","sequence_number":3}""",
            Incomplete("""{"reason":"max_output_tokens"}""", "null"));

        (List<ModelEvent> events, _) = await ReadAsync(body);

        Assert.Equal([new ToolCallStart("call_a", "read"), new ToolCallArgsDelta("call_a", "{\"pa"), new ToolCallEnd("call_a"), new Stop(StopReason.MaxTokens)], events);
    }

    [Fact]
    public async Task Usage_counts_cache_reads_cache_writes_their_twelve_hour_part_and_reasoning()
    {
        const string Figures = """{"input_tokens":12000,"input_tokens_details":{"cached_tokens":4000,"cache_write_tokens":7000,"cache_write_tokens_details":{"ttl_30m_tokens":3000,"ttl_12h_tokens":4000}},"output_tokens":900,"output_tokens_details":{"reasoning_tokens":600},"total_tokens":12900}""";

        (List<ModelEvent> events, _) = await ReadAsync(Stream(Created, Message, Text("x"), MessageDone, Completed(Figures)));
        (List<ModelEvent> sparse, _) = await ReadAsync(Stream(Created, Completed("""{"input_tokens":5,"input_tokens_details":null}""")));
        (List<ModelEvent> none, _) = await ReadAsync(Stream(Created, Completed("null")));

        Assert.Equal([new TextDelta("x"), new Usage(12000, 900, CachedInput: 4000, CacheWrite: 7000, CacheWriteLong: 4000, Reasoning: 600), new Stop(StopReason.EndTurn)], events);
        Assert.Equal([new Usage(5, 0), new Stop(StopReason.EndTurn)], sparse);
        Assert.Equal([new Stop(StopReason.EndTurn)], none);
    }

    [Theory]
    [InlineData("server_error", "The model failed to generate a response.", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData("rate_limit_exceeded", "Rate limit reached.", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData("context_length_exceeded", "Your input exceeds the context window of this model.", "AG1-PRV-018", ErrorClass.Capacity)]
    [InlineData("invalid_prompt", "Invalid prompt.", "AG1-PRV-019", ErrorClass.External)]
    public async Task A_failed_response_is_one_error_classified_by_its_code_with_its_words(string code, string message, string expected, ErrorClass errorClass)
    {
        string failed = "{\"type\":\"response.failed\",\"response\":{\"id\":\"resp_1\",\"status\":\"failed\",\"error\":{\"code\":\"" + code + "\",\"message\":\"" + message + "\"},\"usage\":null},\"sequence_number\":3}";

        (List<ModelEvent> events, _) = await ReadAsync(Stream(Created, Message, Text("x"), failed, Completed(Usage)));

        Assert.Equal([new TextDelta("x"), new Error(errorClass, expected, Message: message)], events);
    }

    [Fact]
    public async Task An_error_event_mid_stream_is_one_error_with_its_words_and_the_request_id_its_headers_gave_and_nothing_after_it()
    {
        string body = Stream(
            Created,
            Message,
            Text("Hel"),
            """{"type":"error","code":"rate_limit_exceeded","message":"Rate limit\nreached.","param":null,"sequence_number":4}""",
            Text("lo."),
            Completed(Usage));
        var egress = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new ChunkedStream(Encoding.UTF8.GetBytes(body), static () => 5), headers: [new("x-request-id", "req_7f3a")])));

        List<ModelEvent> events = await CollectAsync(egress);

        Assert.Equal([new TextDelta("Hel"), new Error(ErrorClass.Transient, "AG1-PRV-017", Message: "Rate limit reached.", RequestId: "req_7f3a")], events);
    }

    [Fact]
    public async Task A_stream_that_ends_before_the_answer_does_is_one_truncation_error_wherever_it_is_cut()
    {
        byte[] whole = Encoding.UTF8.GetBytes(Stream(Created, Message, Text("Hel"), Text("lo."), MessageDone, Completed(Usage)));
        int end = Encoding.UTF8.GetString(whole).IndexOf("event: response.completed", StringComparison.Ordinal);
        for (int cut = 0; cut <= end; cut++)
        {
            (List<ModelEvent> events, _) = await ReadAsync(Encoding.UTF8.GetString(whole[..cut]));

            Assert.Equal(new Error(ErrorClass.External, "AG1-PRV-010"), events[^1]);
            Assert.Single(events.OfType<Error>());
            Assert.Empty(events.OfType<Stop>());
        }
    }

    [Fact]
    public async Task Events_and_items_of_kinds_not_known_are_ignored_and_counted()
    {
        string body = Stream(
            Created,
            """{"type":"response.future_event","sequence_number":1}""",
            """{"type":"response.output_item.added","output_index":0,"item":{"id":"ws_1","type":"web_search_call","status":"in_progress"},"sequence_number":2}""",
            """{"type":"response.output_item.done","output_index":0,"item":{"id":"ws_1","type":"web_search_call","status":"completed"},"sequence_number":3}""",
            """{"type":"response.output_item.added","output_index":1,"item":{"id":"msg_1","status":"in_progress","type":"message","role":"assistant","content":[]},"sequence_number":4}""",
            Text("x", index: 1),
            """{"type":"response.output_item.done","output_index":1,"item":{"id":"msg_1","status":"completed","type":"message","role":"assistant","content":[]},"sequence_number":6}""",
            Completed(Usage));

        (List<ModelEvent> events, int ignored) = await ReadAsync(body);

        Assert.Equal([new TextDelta("x"), new Usage(12, 3), new Stop(StopReason.EndTurn)], events);
        Assert.Equal(2, ignored);
    }

    [Fact]
    public async Task An_image_the_image_generation_tool_made_is_its_image_output_in_its_format_when_its_item_is_done()
    {
        // The shape of the image_generation tool's item in OpenAI's documentation of 2026-12-05: its result is the image as base64,
        // its output_format png unless asked otherwise; partial images are not asked for, so none arrive.
        string body = Stream(
            Created,
            """{"type":"response.output_item.added","output_index":0,"item":{"id":"ig_1","type":"image_generation_call","status":"in_progress"},"sequence_number":1}""",
            """{"type":"response.image_generation_call.generating","output_index":0,"item_id":"ig_1","sequence_number":2}""",
            """{"type":"response.output_item.done","output_index":0,"item":{"id":"ig_1","type":"image_generation_call","status":"completed","output_format":"webp","result":"UklGRg=="},"sequence_number":3}""",
            """{"type":"response.output_item.added","output_index":1,"item":{"id":"ig_2","type":"image_generation_call","status":"in_progress"},"sequence_number":4}""",
            """{"type":"response.output_item.done","output_index":1,"item":{"id":"ig_2","type":"image_generation_call","status":"completed","result":"iVBORw0KGgo="},"sequence_number":5}""",
            """{"type":"response.output_item.added","output_index":2,"item":{"id":"msg_1","status":"in_progress","type":"message","role":"assistant","content":[]},"sequence_number":6}""",
            Text("Two pictures.", index: 2),
            """{"type":"response.output_item.done","output_index":2,"item":{"id":"msg_1","status":"completed","type":"message","role":"assistant","content":[]},"sequence_number":8}""",
            Completed(Usage));

        (List<ModelEvent> events, int ignored) = await ReadAsync(body);

        Assert.Equal(
            [new ImageOutput("image/webp", "UklGRg=="), new ImageOutput("image/png", "iVBORw0KGgo="), new TextDelta("Two pictures."), new Usage(12, 3), new Stop(StopReason.EndTurn)],
            events);
        Assert.Equal(1, ignored);
    }

    [Theory]
    [InlineData("data: not json\n\n")]
    [InlineData("data: [1]\n\n")]
    [InlineData("data: {\"sequence_number\":2}\n\n")]
    [InlineData("event: response.output_text.delta\ndata: {\"type\":\"response.completed\",\"response\":{}}\n\n")]
    [InlineData("event: response.output_text.delta\ndata: {\"type\":\"response.output_text.delta\",\"delta\":5}\n\n")]
    [InlineData("event: response.output_item.added\ndata: {\"type\":\"response.output_item.added\",\"output_index\":0,\"item\":{\"type\":\"message\"}}\n\n")]
    [InlineData("event: response.output_item.added\ndata: {\"type\":\"response.output_item.added\",\"output_index\":1,\"item\":{\"type\":\"function_call\",\"name\":\"ls\"}}\n\n")]
    [InlineData("event: response.output_item.added\ndata: {\"type\":\"response.output_item.added\",\"output_index\":1,\"item\":{\"type\":\"function_call\",\"call_id\":\"c\"}}\n\n")]
    [InlineData("event: response.output_item.added\ndata: {\"type\":\"response.output_item.added\",\"item\":{\"type\":\"message\"}}\n\n")]
    [InlineData("event: response.output_item.done\ndata: {\"type\":\"response.output_item.done\",\"output_index\":4,\"item\":{\"type\":\"message\"}}\n\n")]
    [InlineData("event: response.function_call_arguments.delta\ndata: {\"type\":\"response.function_call_arguments.delta\",\"output_index\":0,\"delta\":\"{}\"}\n\n")]
    [InlineData("event: response.function_call_arguments.delta\ndata: {\"type\":\"response.function_call_arguments.delta\",\"output_index\":7,\"delta\":\"{}\"}\n\n")]
    [InlineData("event: response.completed\ndata: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"input_tokens\":-1}}}\n\n")]
    [InlineData("event: response.completed\ndata: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"input_tokens\":\"12\"}}}\n\n")]
    [InlineData("event: response.completed\ndata: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"input_tokens\":99999999999}}}\n\n")]
    [InlineData("event: response.completed\ndata: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"input_tokens\":5,\"input_tokens_details\":{\"cached_tokens\":4,\"cache_write_tokens\":2}}}}\n\n")]
    [InlineData("event: response.completed\ndata: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"input_tokens\":5,\"input_tokens_details\":{\"cache_write_tokens\":2,\"cache_write_tokens_details\":{\"ttl_12h_tokens\":3}}}}}\n\n")]
    [InlineData("event: response.completed\ndata: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"output_tokens\":5,\"output_tokens_details\":{\"reasoning_tokens\":6}}}}\n\n")]
    [InlineData("event: response.completed\ndata: {\"type\":\"response.completed\",\"response\":{\"usage\":[]}}\n\n")]
    [InlineData("event: response.completed\ndata: {\"type\":\"response.completed\"}\n\n")]
    public async Task An_event_that_does_not_fit_is_one_malformed_error_and_nothing_after_it(string after)
    {
        string body = "event: response.created\ndata: " + Created + "\n\n" + "event: response.output_item.added\ndata: " + Message + "\n\n" + after + "event: response.completed\ndata: " + Completed(Usage) + "\n\n";

        (List<ModelEvent> events, _) = await ReadAsync(body);

        Assert.Equal(new Error(ErrorClass.External, "AG1-PRV-002"), events[^1]);
        Assert.Single(events.OfType<Error>());
        Assert.Empty(events.OfType<Stop>());
    }

    [Fact]
    public async Task A_completed_answer_with_a_call_still_open_or_a_call_that_changes_its_id_is_malformed()
    {
        (List<ModelEvent> open, _) = await ReadAsync(Stream(Created, Call(0, "fc_a", "call_a", "ls"), Completed(Usage)));
        (List<ModelEvent> changed, _) = await ReadAsync(Stream(Created, Call(0, "fc_a", "call_a", "ls"), CallDone(0, "fc_a", "call_b", "ls", "{}"), Completed(Usage)));

        Assert.Equal([new ToolCallStart("call_a", "ls"), new Error(ErrorClass.External, "AG1-PRV-002")], open);
        Assert.Equal([new ToolCallStart("call_a", "ls"), new Error(ErrorClass.External, "AG1-PRV-002")], changed);
    }

    [Theory]
    [InlineData(Created, false)]
    [InlineData("""{"type":"response.in_progress","response":{}}""", false)]
    [InlineData(Message, true)]
    [InlineData("""{"type":"error","code":"server_error","message":"x"}""", true)]
    public void Content_begins_with_the_first_output_item_or_a_failure(string data, bool began)
    {
        var events = new ResponsesEvents();
        using JsonDocument parsed = JsonDocument.Parse(data);

        events.Map(new SseEvent(parsed.RootElement.GetProperty("type").GetString()!, data), []);

        Assert.Equal(began, events.Began);
    }

    [Fact]
    public void A_profile_of_another_protocol_or_an_invalid_one_and_a_trailing_answer_are_refused_before_anything_is_sent()
    {
        var egress = ScriptedEgress.Serving([]);
        var provider = new ResponsesProvider(egress, new FakeTimeProvider());
        var prefill = new ModelRequest("s", [new UserMessage("Hi."), new AssistantMessage([new TextBlock("Sure")])], [], 10, ModelEffort.None);

        Assert.Equal(ErrorCodes.ProviderProfileInvalid, Assert.Throws<Ag1Exception>(() => provider.StreamAsync(Request, OpenAi with { Protocol = ProviderProtocol.OpenAiCompat }, Ct)).Code);
        Assert.Equal(ErrorCodes.ProviderProfileInvalid, Assert.Throws<Ag1Exception>(() => provider.StreamAsync(Request, OpenAi with { Model = string.Empty }, Ct)).Code);
        Assert.Equal(ErrorCodes.ProviderRequestInvalid, Assert.Throws<Ag1Exception>(() => provider.StreamAsync(prefill, OpenAi, Ct)).Code);
        Assert.Empty(egress.Sent);
        Assert.Throws<ArgumentNullException>(() => new ResponsesProvider(null!, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new ResponsesProvider(egress, null!));
    }

    [Fact]
    public async Task The_provider_sends_the_built_request_and_a_failed_status_is_one_classified_error()
    {
        var egress = ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Stream(Created, Message, Text("x"), MessageDone, Completed(Usage))));
        var refused = ScriptedEgress.Serving("""{"error":{"message":"Incorrect API key provided.","type":"invalid_request_error","param":null,"code":"invalid_api_key"}}"""u8.ToArray(), status: 401, contentType: "application/json");

        Assert.Equal([new TextDelta("x"), new Usage(12, 3), new Stop(StopReason.EndTurn)], await CollectAsync(egress));
        EgressRequest sent = Assert.Single(egress.Sent);
        Assert.Equal(ResponsesRequest.Body(Request, OpenAi), sent.Body!.Value.ToArray());
        Assert.Equal("https://api.openai.com/v1/responses", sent.Uri.AbsoluteUri);
        Assert.Equal([new Error(ErrorClass.External, "AG1-PRV-020", Message: "Incorrect API key provided.")], await CollectAsync(refused));
    }

    /// <summary>Each JSON event as an SSE event named by its type.</summary>
    private static string Stream(params string[] events)
    {
        var body = new StringBuilder();
        foreach (string data in events)
        {
            using JsonDocument parsed = JsonDocument.Parse(data);
            body.Append("event: ").Append(parsed.RootElement.GetProperty("type").GetString()).Append('\n').Append("data: ").Append(data).Append("\n\n");
        }

        return body.ToString();
    }

    private static string Text(string delta, int index = 0) =>
        "{\"type\":\"response.output_text.delta\",\"item_id\":\"msg_1\",\"output_index\":" + index + ",\"content_index\":0,\"delta\":\"" + Escaped(delta) + "\",\"sequence_number\":3,\"logprobs\":[]}";

    /// <summary>Text as the inside of a JSON string.</summary>
    private static string Escaped(string text) => JsonEncodedText.Encode(text).ToString();

    private static string Call(int index, string itemId, string callId, string name) =>
        "{\"type\":\"response.output_item.added\",\"output_index\":" + index + ",\"item\":{\"id\":\"" + itemId + "\",\"type\":\"function_call\",\"status\":\"in_progress\",\"arguments\":\"\",\"call_id\":\"" + callId + "\",\"name\":\"" + name + "\"},\"sequence_number\":2}";

    private static string CallDone(int index, string itemId, string callId, string name, string escapedArguments) =>
        "{\"type\":\"response.output_item.done\",\"output_index\":" + index + ",\"item\":{\"id\":\"" + itemId + "\",\"type\":\"function_call\",\"status\":\"completed\",\"arguments\":\"" + escapedArguments + "\",\"call_id\":\"" + callId + "\",\"name\":\"" + name + "\"},\"sequence_number\":8}";

    private static string Completed(string usage) =>
        "{\"type\":\"response.completed\",\"response\":{\"id\":\"resp_1\",\"object\":\"response\",\"status\":\"completed\",\"error\":null,\"incomplete_details\":null,\"store\":false,\"usage\":" + usage + "},\"sequence_number\":99}";

    private static string Incomplete(string details, string usage) =>
        "{\"type\":\"response.incomplete\",\"response\":{\"id\":\"resp_1\",\"object\":\"response\",\"status\":\"incomplete\",\"error\":null,\"incomplete_details\":" + details + ",\"usage\":" + usage + "},\"sequence_number\":99}";

    private static async Task<(List<ModelEvent> Events, int Ignored)> ReadAsync(string body, Func<int>? chunks = null)
    {
        ScriptedEgress egress = ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body), chunks);
        var events = new List<ModelEvent>();
        await using var reader = new ProviderStream(egress, ResponsesRequest.Build(Request, OpenAi), new ResponsesEvents(), OpenAi, new FakeTimeProvider(), Ct);
        while (await reader.NextAsync() is { } next)
        {
            // The digest of the body that left is the first event of every answer; the tests of the answer itself leave it aside (V15).
            if (next is not RequestSent)
            {
                events.Add(next);
            }
        }

        return (events, reader.Ignored);
    }

    private static async Task<List<ModelEvent>> CollectAsync(ScriptedEgress egress)
    {
        var provider = new ResponsesProvider(egress, new FakeTimeProvider());
        var events = new List<ModelEvent>();
        await foreach (ModelEvent one in provider.StreamAsync(Request, OpenAi, Ct))
        {
            // The digest of the body that left is the first event of every answer; the tests of the answer itself leave it aside (V15).
            if (one is not RequestSent)
            {
                events.Add(one);
            }
        }

        return events;
    }
}
