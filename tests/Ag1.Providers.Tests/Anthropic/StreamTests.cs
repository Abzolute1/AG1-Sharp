using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Providers.Anthropic;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Providers.Tests.Anthropic;

/// <summary>
/// The Anthropic exchange around the mapping (plan revision 62, design notes C4 to C7):
/// every failure becomes the response's one error, with the class contract 8 gives it; the prefill and idle waits; what
/// is malformed; what is ignored and counted; the profile and the request refused before anything is sent.
/// </summary>
public sealed class StreamTests
{
    private const string Start = "event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"usage\":{\"input_tokens\":5,\"output_tokens\":1}}}\n\n";
    private const string Stop = "event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"},\"usage\":{\"output_tokens\":3}}\n\nevent: message_stop\ndata: {\"type\":\"message_stop\"}\n\n";
    private const string Open0 = "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\"}}\n\n";
    private const string OpenTool = "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"tool_use\",\"id\":\"t\",\"name\":\"ls\"}}\n\n";
    private const string Open1 = "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":1,\"content_block\":{\"type\":\"text\"}}\n\n";
    private const string Close0 = "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":0}\n\n";
    private const string Close1 = "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":1}\n\n";

    private static readonly ModelRequest Request = new("s", [new UserMessage("tail")], [], 1_000, ModelEffort.None);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(429, """{"type":"error","error":{"type":"rate_limit_error","message":"x"}}""", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(529, "", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(413, "not json", "AG1-PRV-018", ErrorClass.Capacity)]
    [InlineData(400, """{"error":{"type":"request_too_large"}}""", "AG1-PRV-018", ErrorClass.Capacity)]
    [InlineData(401, """{"error":{"type":"authentication_error"}}""", "AG1-PRV-020", ErrorClass.External)]
    [InlineData(404, """{"error":{"type":"not_found_error"}}""", "AG1-PRV-019", ErrorClass.External)]
    [InlineData(302, "", "AG1-PRV-019", ErrorClass.External)]
    public async Task A_failed_response_is_one_error_classified_by_its_status_and_type(int status, string body, string code, ErrorClass errorClass)
    {
        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body), status: status));

        Error error = Assert.IsType<Error>(Assert.Single(events));
        Assert.Equal(code, error.Code);
        Assert.Equal(errorClass, error.Class);
    }

    [Fact]
    public async Task A_success_that_is_not_an_event_stream_is_malformed()
    {
        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving("{}"u8.ToArray(), contentType: "application/json"));

        Assert.Equal([new Error(ErrorClass.External, "AG1-PRV-002")], events);
    }

    [Fact]
    public async Task What_the_egress_refuses_and_a_broken_transfer_are_the_response_s_one_error_with_their_own_codes()
    {
        var offline = new ScriptedEgress((_, _) => throw new Ag1Exception(ErrorCodes.OfflineViolation, "offline"));
        var broken = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new FailingStream(Encoding.UTF8.GetBytes(Start)))));

        Assert.Equal([new Error(ErrorClass.Policy, "AG1-PRV-008", Message: "offline")], await CollectAsync(offline));
        Assert.Equal([new Usage(5, 1), new Error(ErrorClass.Transient, "AG1-PRV-015")], await CollectAsync(broken));
    }

    [Fact]
    public async Task A_failed_response_keeps_the_provider_s_words_redacted_and_cut_and_its_request_id_and_the_class_ignores_both()
    {
        // Audit 2026-12-02, P3: what the provider said and the id of the request are kept to be shown; the class is the status's
        // and the type's only.
        const string Key = "sk-ant-api03-0123456789abcdefghijklmnopqrstuvwxyz0123456789";
        string words = "Your credit balance is too low. Key " + Key + " is fine.\\n\\u001b[31m" + new string('x', 900);
        string body = "{\"type\":\"error\",\"error\":{\"type\":\"invalid_request_error\",\"message\":\"" + words + "\"},\"request_id\":\"req_body\"}";
        var egress = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new MemoryStream(Encoding.UTF8.GetBytes(body)), 400, "application/json", new KeyValuePair<string, string>("request-id", "req_011CXyz"))));

        Error error = Assert.IsType<Error>(Assert.Single(await CollectAsync(egress)));

        Assert.Equal((ErrorClass.External, "AG1-PRV-019", "req_011CXyz"), (error.Class, error.Code, error.RequestId));
        Assert.StartsWith("Your credit balance is too low. Key ", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Key, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', error.Message!);
        Assert.DoesNotContain('\n', error.Message!);
        Assert.Equal(Error.MaxMessageChars, error.Message!.Length);
        Assert.EndsWith("…", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_error_event_in_the_stream_keeps_its_words_and_the_request_id_of_the_response_headers()
    {
        string body = Start + "event: error\ndata: {\"type\":\"error\",\"error\":{\"type\":\"overloaded_error\",\"message\":\"Overloaded\"}}\n\n";
        var egress = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new MemoryStream(Encoding.UTF8.GetBytes(body)), headers: new KeyValuePair<string, string>("request-id", "req_stream"))));

        Assert.Equal([new Usage(5, 1), new Error(ErrorClass.Transient, "AG1-PRV-017", Message: "Overloaded", RequestId: "req_stream")], await CollectAsync(egress));
    }

    [Theory]
    [InlineData("model_context_window_exceeded", false, StopReason.MaxTokens)]
    [InlineData("a_reason_from_next_year", false, StopReason.EndTurn)]
    [InlineData("a_reason_from_next_year", true, StopReason.ToolUse)]
    public async Task A_stop_reason_the_table_does_not_know_keeps_the_complete_answer(string reason, bool called, StopReason expected)
    {
        // Audit 2026-12-02, P8: an unknown reason is read from the answer itself, never a reason to lose it.
        string block = called
            ? "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"tool_use\",\"id\":\"t\",\"name\":\"ls\",\"input\":{}}}\n\n" + Close0
            : Open0 + "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"Done.\"}}\n\n" + Close0;
        string stop = "event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"" + reason + "\"}}\n\nevent: message_stop\ndata: {\"type\":\"message_stop\"}\n\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Start + block + stop)));

        Assert.Empty(events.OfType<Error>());
        Assert.Equal(new Stop(expected), events[^1]);
        Assert.Equal(called, events.OfType<ToolCallEnd>().Any());
    }

    [Fact]
    public async Task The_prefill_wait_runs_until_content_begins()
    {
        var time = new FakeTimeProvider();
        ProviderProfile profile = ProviderProfile.AnthropicDefault with { PrefillTimeoutMs = 10_000, IdleTimeoutMs = 2_000 };
        using var silent = new GatedStream(Encoding.UTF8.GetBytes(Start));
        Task<List<ModelEvent>> reading = CollectAsync(new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(silent))), profile, time);

        // Pings are not content: they do not end the prefill wait.
        await WaitingAsync(silent, reading);
        time.Advance(TimeSpan.FromMilliseconds(5_000));
        await silent.FeedAsync(Encoding.UTF8.GetBytes("event: ping\ndata: {\"type\":\"ping\"}\n\n"));
        await WaitingAsync(silent, reading);
        time.Advance(TimeSpan.FromMilliseconds(5_000));

        Assert.Equal([new Usage(5, 1), new Error(ErrorClass.Transient, "AG1-PRV-021")], await reading.WaitAsync(Ct));
    }

    [Fact]
    public async Task Once_content_began_bytes_keep_the_answer_alive_beyond_the_prefill_wait_and_silence_ends_it()
    {
        var time = new FakeTimeProvider();
        ProviderProfile profile = ProviderProfile.AnthropicDefault with { PrefillTimeoutMs = 10_000, IdleTimeoutMs = 2_000 };

        // Alive: eight steps of just under the idle wait, sixteen seconds in all, each bringing bytes, then the end.
        using var alive = new GatedStream(Encoding.UTF8.GetBytes(Start + Open0));
        Task<List<ModelEvent>> kept = CollectAsync(new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(alive))), profile, time);
        for (int step = 0; step < 8; step++)
        {
            await WaitingAsync(alive, kept);
            time.Advance(TimeSpan.FromMilliseconds(1_999));
            await alive.FeedAsync(Encoding.UTF8.GetBytes("event: ping\ndata: {\"type\":\"ping\"}\n\n"));
        }

        await WaitingAsync(alive, kept);
        await alive.FeedAsync(Encoding.UTF8.GetBytes(Close0 + Stop));
        Assert.Equal([new Usage(5, 1), new Usage(0, 2), new Stop(StopReason.EndTurn)], await kept.WaitAsync(Ct));

        // Silent: content began, then nothing for the idle wait.
        using var silent = new GatedStream(Encoding.UTF8.GetBytes(Start + Open0));
        Task<List<ModelEvent>> ended = CollectAsync(new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(silent))), profile, time);
        await WaitingAsync(silent, ended);
        time.Advance(TimeSpan.FromMilliseconds(2_000));

        Assert.Equal([new Usage(5, 1), new Error(ErrorClass.Transient, "AG1-PRV-021")], await ended.WaitAsync(Ct));
    }

    [Fact]
    public async Task The_caller_s_cancellation_is_not_an_error_it_propagates()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var silent = new GatedStream(Encoding.UTF8.GetBytes(Start));
        Task<List<ModelEvent>> reading = CollectAsync(new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(silent))), cancel: cancel.Token);
        await WaitingAsync(silent, reading);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
    }

    [Theory]
    [InlineData("data: not json\n\n")]
    [InlineData("event: content_block_start\ndata: {\"type\":\"message_start\"}\n\n")]
    [InlineData(Open1 + Close1)]
    [InlineData(Open0 + "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":1,\"delta\":{\"type\":\"text_delta\",\"text\":\"x\"}}\n\n" + Close0)]
    [InlineData("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"x\"}}\n\n")]
    [InlineData(OpenTool + "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"x\"}}\n\n" + Close0)]
    [InlineData(OpenTool + "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"thinking_delta\",\"thinking\":\"x\"}}\n\n" + Close0)]
    [InlineData(Open0 + "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"signature_delta\",\"signature\":\"s\"}}\n\n" + Close0)]
    [InlineData(Open0 + "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"{}\"}}\n\n" + Close0)]
    [InlineData(Open0 + "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":1,\"content_block\":{\"type\":\"text\"}}\n\n" + Close1)]
    [InlineData(Open0 + "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":1}\n\n")]
    [InlineData(Open0 + "event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"}}\n\n" + Close0)]
    [InlineData("event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"usage\":{\"input_tokens\":5}}}\n\n")]
    [InlineData("event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{},\"usage\":{\"input_tokens\":4}}\n\n")]
    [InlineData("event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"tool_use\",\"name\":\"ls\"}}\n\n" + Close0)]
    [InlineData("event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":\"0\",\"content_block\":{\"type\":\"text\"}}\n\n" + Close0)]
    [InlineData("event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{},\"usage\":{\"output_tokens\":99999999999}}\n\n")]
    public async Task A_payload_that_does_not_fit_the_table_is_one_malformed_error_and_nothing_after_it(string after)
    {
        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Start + after + Stop)));

        Assert.Equal(new Error(ErrorClass.External, "AG1-PRV-002"), events[^1]);
        Assert.Single(events.OfType<Error>());
        Assert.Empty(events.OfType<Stop>());
    }

    [Fact]
    public async Task A_payload_before_the_message_starts_is_malformed_and_one_whose_type_is_not_its_name_too()
    {
        // A block before the message, in a stream that is otherwise whole.
        Assert.Equal([new Error(ErrorClass.External, "AG1-PRV-002")], await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Open0 + Close0 + Start + Stop))));
        Assert.Equal([new Error(ErrorClass.External, "AG1-PRV-002")], await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes("event: ping\ndata: {\"type\":\"pong\"}\n\n"))));
        Assert.Equal([new Error(ErrorClass.External, "AG1-PRV-002")], await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes("data: {\"type\":7}\n\n"))));
    }

    [Fact]
    public async Task A_nameless_event_takes_its_type_as_its_name_and_nothing_is_read_after_message_stop()
    {
        string nameless = "data: {\"type\":\"message_start\",\"message\":{\"usage\":{\"input_tokens\":5,\"output_tokens\":1}}}\n\n";
        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(nameless + Stop + "data: not json\n\n")));

        Assert.Equal([new Usage(5, 1), new Usage(0, 2), new Stop(StopReason.EndTurn)], events);
    }

    [Fact]
    public async Task Unknown_deltas_and_the_deltas_of_an_opaque_block_are_ignored_and_counted()
    {
        string body = Start
            + "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"Hi\"}}\n\n"
            + "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"citations_delta\"}}\n\n"
            + "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":0}\n\n"
            + "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":1,\"content_block\":{\"type\":\"server_widget\",\"n\":1}}\n\n"
            + "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":1,\"delta\":{\"type\":\"text_delta\",\"text\":\"x\"}}\n\n"
            + "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":1}\n\n"
            + Stop;

        (List<ModelEvent> events, int ignored) = await ConformanceTests.ReadAsync(Encoding.UTF8.GetBytes(body), static () => int.MaxValue);

        Assert.Equal([new Usage(5, 1), new TextDelta("Hi"), new OpaqueContent("""{"type":"server_widget","n":1}"""), new Usage(0, 2), new Stop(StopReason.EndTurn)], events);
        Assert.Equal(2, ignored);
    }

    [Fact]
    public async Task A_call_that_streamed_no_input_takes_the_input_its_start_held_and_a_start_s_signature_signs_its_block()
    {
        string body = Start
            + "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"thinking\",\"thinking\":\"Held.\",\"signature\":\"sig-start\"}}\n\n"
            + "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":0}\n\n"
            + "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":1,\"content_block\":{\"type\":\"tool_use\",\"id\":\"t1\",\"name\":\"read\",\"input\":{\"path\":\"a.txt\"}}}\n\n"
            + "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":1}\n\n"
            + "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":2,\"content_block\":{\"type\":\"tool_use\",\"id\":\"t2\",\"name\":\"read\",\"input\":{\"path\":\"x\"}}}\n\n"
            + "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":2,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"{\\\"path\\\":\\\"b\\\"}\"}}\n\n"
            + "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":2}\n\n"
            + "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":3,\"content_block\":{\"type\":\"thinking\",\"thinking\":\"\",\"signature\":\"sig-start\"}}\n\n"
            + "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":3,\"delta\":{\"type\":\"signature_delta\",\"signature\":\"sig-delta\"}}\n\n"
            + "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":3}\n\n"
            + Stop.Replace("end_turn", "tool_use", StringComparison.Ordinal);

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)));

        Assert.Equal(
            [
                new Usage(5, 1), new ThinkingDelta("Held."), new ThinkingSignature("sig-start"),
                new ToolCallStart("t1", "read"), new ToolCallArgsDelta("t1", """{"path":"a.txt"}"""), new ToolCallEnd("t1"),
                new ToolCallStart("t2", "read"), new ToolCallArgsDelta("t2", """{"path":"b"}"""), new ToolCallEnd("t2"),
                new ThinkingSignature("sig-delta"),
                new Usage(0, 2), new Stop(StopReason.ToolUse),
            ],
            events);
    }

    [Fact]
    public async Task Usage_counts_every_input_token_and_emits_only_what_the_cumulative_figures_add()
    {
        string body = "event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"usage\":{\"input_tokens\":10,\"cache_creation_input_tokens\":100,\"cache_read_input_tokens\":1000,\"output_tokens\":1}}}\n\n"
            + "event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"},\"usage\":{\"input_tokens\":10,\"cache_creation_input_tokens\":100,\"cache_read_input_tokens\":1000,\"output_tokens\":1}}\n\n"
            + "event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{},\"usage\":{\"input_tokens\":12,\"cache_creation_input_tokens\":100,\"cache_read_input_tokens\":1000,\"output_tokens\":7}}\n\n"
            + "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)));

        // The 100 written to the cache are billed apart, so they are told apart (the cost meter of 2026-12-03).
        Assert.Equal([new Usage(1_110, 1, 1_000, CacheWrite: 100), new Usage(2, 6), new Stop(StopReason.EndTurn)], events);
    }

    [Fact]
    public async Task Cache_writes_for_an_hour_are_told_apart_from_those_for_five_minutes()
    {
        string body = "event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"usage\":{\"input_tokens\":10,\"cache_creation_input_tokens\":300,\"cache_creation\":{\"ephemeral_5m_input_tokens\":100,\"ephemeral_1h_input_tokens\":200},\"cache_read_input_tokens\":0,\"output_tokens\":1}}}\n\n"
            + "event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"},\"usage\":{\"output_tokens\":9}}\n\n"
            + "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)));

        Assert.Equal([new Usage(310, 1, CacheWrite: 300, CacheWriteLong: 200), new Usage(0, 8), new Stop(StopReason.EndTurn)], events);
    }

    [Fact]
    public async Task A_message_that_starts_with_nothing_counted_still_reports_its_usage()
    {
        string body = "event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"usage\":{\"input_tokens\":0,\"output_tokens\":0}}}\n\n" + Stop;

        Assert.Equal([new Usage(0, 0), new Usage(0, 3), new Stop(StopReason.EndTurn)], await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body))));
    }

    [Fact]
    public void The_mapper_gives_one_error_at_most_and_maps_nothing_once_it_has_ended()
    {
        var events = new AnthropicEvents();
        var output = new List<ModelEvent>();

        events.Fail(output, ErrorCodes.ProviderTransient);
        events.Fail(output, ErrorCodes.ProviderRejected);
        events.End(output);
        events.Map(new Ag1.Providers.Sse.SseEvent("ping", "{\"type\":\"ping\"}"), output);

        Assert.Equal([new Error(ErrorClass.Transient, "AG1-PRV-017")], output);
        Assert.True(events.Ended);
        Assert.False(events.Stopped);
    }

    [Fact]
    public async Task A_profile_of_another_protocol_or_an_invalid_one_and_a_trailing_answer_are_refused_before_anything_is_sent()
    {
        var egress = ScriptedEgress.Serving([]);
        var provider = new AnthropicProvider(egress, new FakeTimeProvider());
        var prefill = new ModelRequest("s", [new UserMessage("Hi."), new AssistantMessage([new TextBlock("Sure")])], [], 10, ModelEffort.None);

        Assert.Equal(ErrorCodes.ProviderProfileInvalid, Assert.Throws<Ag1Exception>(() => provider.StreamAsync(Request, ProviderProfile.LocalDefault, Ct)).Code);
        Assert.Equal(ErrorCodes.ProviderProfileInvalid, Assert.Throws<Ag1Exception>(() => provider.StreamAsync(Request, ProviderProfile.AnthropicDefault with { Model = string.Empty }, Ct)).Code);
        Assert.Equal(ErrorCodes.ProviderRequestInvalid, Assert.Throws<Ag1Exception>(() => provider.StreamAsync(prefill, ProviderProfile.AnthropicDefault, Ct)).Code);
        Assert.Empty(egress.Sent);
        Assert.Throws<ArgumentNullException>(() => new AnthropicProvider(null!, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new AnthropicProvider(egress, null!));
    }

    [Fact]
    public async Task The_provider_sends_the_built_request_and_streams_the_answer()
    {
        byte[] stream = Encoding.UTF8.GetBytes(Start + "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}\n\nevent: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"Hi.\"}}\n\nevent: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":0}\n\n" + Stop);
        var egress = ScriptedEgress.Serving(stream);
        var provider = new AnthropicProvider(egress, new FakeTimeProvider());
        var events = new List<ModelEvent>();
        await foreach (ModelEvent one in provider.StreamAsync(Request, ProviderProfile.AnthropicDefault, Ct))
        {
            events.Add(one);
        }

        // The first event names the body that left by its digest (audit 2026-12-02, V15).
        EgressRequest sent = Assert.Single(egress.Sent);
        byte[] body = AnthropicRequest.Body(Request, ProviderProfile.AnthropicDefault);
        Assert.Equal([new RequestSent(Sha256Digest.Compute(body).ToString(), body.Length), new Usage(5, 1), new TextDelta("Hi."), new Usage(0, 2), new Stop(StopReason.EndTurn)], events);
        Assert.Equal(body, sent.Body!.Value.ToArray());
    }

    /// <summary>Waits until the reader of <paramref name="stream"/> is blocked for more; a reading that ended first fails the test with what it read.</summary>
    private static async Task WaitingAsync(GatedStream stream, Task<List<ModelEvent>> reading)
    {
        await Task.WhenAny(stream.Waiting, reading).WaitAsync(Ct);
        if (reading.IsCompleted)
        {
            Assert.Fail("The answer ended while the test still fed it: " + string.Join(", ", await reading));
        }
    }

    private static async Task<List<ModelEvent>> CollectAsync(ScriptedEgress egress, ProviderProfile? profile = null, TimeProvider? time = null, CancellationToken? cancel = null)
    {
        var provider = new AnthropicProvider(egress, time ?? new FakeTimeProvider());
        var events = new List<ModelEvent>();
        await foreach (ModelEvent one in provider.StreamAsync(Request, profile ?? ProviderProfile.AnthropicDefault, cancel ?? Ct))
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
