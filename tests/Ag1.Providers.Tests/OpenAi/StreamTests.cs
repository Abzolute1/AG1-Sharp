using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Providers.OpenAi;
using Ag1.Providers.Sse;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Providers.Tests.OpenAi;

/// <summary>
/// The OpenAI-compatible exchange around the mapping (plan revision 63, design notes C3,
/// C4 and C7): every failure becomes the response's one error, with the class contract 8 gives it; the prefill and idle
/// waits, with a local server's role-only chunks not ending the prefill; what is malformed; what is ignored and
/// counted; the profile and the request refused before
/// anything is sent. Usage and the server's timings are in <see cref="UsageStreamTests"/>.
/// </summary>
public sealed class StreamTests
{
    private const string Role = "data: {\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\"},\"finish_reason\":null}]}\n\n";
    internal const string Text = "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"x\"},\"finish_reason\":null}]}\n\n";
    internal const string Finish = "data: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}]}\n\n";
    internal const string Done = "data: [DONE]\n\n";
    private const string Call0 = "data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"a\",\"type\":\"function\",\"function\":{\"name\":\"ls\",\"arguments\":\"\"}}]}}]}\n\n";

    private static readonly ModelRequest Request = new("s", [new UserMessage("tail")], [], 1_000, ModelEffort.None);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(503, """{"error":{"code":503,"message":"Loading model","type":"unavailable_error"}}""", "AG1-PRV-024", ErrorClass.Transient)]
    [InlineData(500, "", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(400, """{"error":{"code":400,"message":"the request exceeds the available context size","type":"exceed_context_size_error"}}""", "AG1-PRV-018", ErrorClass.Capacity)]
    [InlineData(401, """{"error":{"message":"Incorrect API key provided.","type":"invalid_request_error","code":"invalid_api_key"}}""", "AG1-PRV-020", ErrorClass.External)]
    [InlineData(429, """{"error":{"message":"You exceeded your current quota.","type":"insufficient_quota"}}""", "AG1-PRV-020", ErrorClass.External)]
    [InlineData(429, """{"error":{"message":"Rate limit reached.","type":"requests"}}""", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(404, """{"error":{"type":"not_found_error"}}""", "AG1-PRV-019", ErrorClass.External)]
    public async Task A_failed_response_is_one_error_classified_by_its_status_and_type(int status, string body, string code, ErrorClass errorClass)
    {
        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body), status: status));

        Error error = Assert.IsType<Error>(Assert.Single(events));
        Assert.Equal((code, errorClass), (error.Code, error.Class));
    }

    [Fact]
    public async Task A_success_that_is_not_an_event_stream_is_malformed_and_egress_failures_keep_their_codes()
    {
        var offline = new ScriptedEgress((_, _) => throw new Ag1Exception(ErrorCodes.OfflineViolation, "offline"));
        var refused = new ScriptedEgress((_, _) => throw new Ag1Exception(ErrorCodes.ProviderAddressRefused, "not loopback"));
        var broken = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new FailingStream(Encoding.UTF8.GetBytes(Text)))));

        Assert.Equal([new Error(ErrorClass.External, "AG1-PRV-002")], await CollectAsync(ScriptedEgress.Serving("{}"u8.ToArray(), contentType: "application/json")));
        Assert.Equal([new Error(ErrorClass.Policy, "AG1-PRV-008", Message: "offline")], await CollectAsync(offline));
        Assert.Equal([new Error(ErrorClass.Containment, "AG1-PRV-012", Message: "not loopback")], await CollectAsync(refused));
        Assert.Equal([new TextDelta("x"), new Error(ErrorClass.Transient, "AG1-PRV-015")], await CollectAsync(broken));
    }

    [Fact]
    public async Task Role_only_chunks_and_named_events_do_not_end_a_local_server_s_prefill_wait()
    {
        var time = new FakeTimeProvider();
        ProviderProfile profile = ProviderProfile.LocalDefault with { PrefillTimeoutMs = 10_000, IdleTimeoutMs = 2_000 };
        using var silent = new GatedStream(Encoding.UTF8.GetBytes(Role));
        Task<List<ModelEvent>> reading = CollectAsync(new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(silent))), profile, time);

        // Past the idle wait twice over, the prefill still runs: nothing so far was content.
        await WaitingAsync(silent, reading);
        time.Advance(TimeSpan.FromMilliseconds(5_000));
        await silent.FeedAsync(Encoding.UTF8.GetBytes("event: keepalive\ndata: {}\n\n" + Role));
        await WaitingAsync(silent, reading);
        time.Advance(TimeSpan.FromMilliseconds(4_999));
        await silent.FeedAsync(Encoding.UTF8.GetBytes(Text));
        await WaitingAsync(silent, reading);
        time.Advance(TimeSpan.FromMilliseconds(1_999));

        // Past the prefill wait, the answer is still alive: the text began it. A byte after the deadline shows it, since a
        // read after a wait ran out fails even when that byte raced the timer.
        await silent.FeedAsync(Encoding.UTF8.GetBytes(Role));
        await WaitingAsync(silent, reading);
        await silent.FeedAsync(Encoding.UTF8.GetBytes(Finish + Done));

        Assert.Equal([new TextDelta("x"), new Stop(StopReason.EndTurn)], await reading.WaitAsync(Ct));

        using var never = new GatedStream(Encoding.UTF8.GetBytes(Role));
        Task<List<ModelEvent>> ended = CollectAsync(new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(never))), profile, time);
        await WaitingAsync(never, ended);
        time.Advance(TimeSpan.FromMilliseconds(10_000));

        Assert.Equal([new Error(ErrorClass.Transient, "AG1-PRV-021")], await ended.WaitAsync(Ct));
    }

    [Fact]
    public async Task Progress_reading_the_prompt_starts_the_prefill_wait_again_and_its_absence_still_ends_the_answer()
    {
        // The second live campaign of 2026-12-04 (D-P8-74): a server that says how far it has read a long prompt is working.
        static byte[] Read(int processed) => Encoding.UTF8.GetBytes("data: {\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":null},\"finish_reason\":null}],\"prompt_progress\":{\"total\":9000,\"cache\":0,\"processed\":" + processed.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}}\n\n");
        var time = new FakeTimeProvider();
        ProviderProfile profile = ProviderProfile.LocalDefault with { PrefillTimeoutMs = 10_000, IdleTimeoutMs = 2_000 };
        using var reading = new GatedStream(Read(0));
        Task<List<ModelEvent>> answered = CollectAsync(new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(reading))), profile, time);

        // Three times the prefill wait in all, each step under it: progress keeps the request alive.
        foreach (int processed in (int[])[3_000, 6_000, 9_000])
        {
            await WaitingAsync(reading, answered);
            time.Advance(TimeSpan.FromMilliseconds(9_999));
            await reading.FeedAsync(Read(processed));
        }

        await WaitingAsync(reading, answered);
        await reading.FeedAsync(Encoding.UTF8.GetBytes(Text + Finish + Done));
        Assert.Equal([new PromptProgress(0, 9_000, 0), new PromptProgress(3_000, 9_000, 0), new PromptProgress(6_000, 9_000, 0), new PromptProgress(9_000, 9_000, 0), new TextDelta("x"), new Stop(StopReason.EndTurn)], await answered.WaitAsync(Ct));

        using var stalled = new GatedStream(Read(0));
        Task<List<ModelEvent>> ended = CollectAsync(new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(stalled))), profile, time);
        await WaitingAsync(stalled, ended);
        time.Advance(TimeSpan.FromMilliseconds(10_000));
        Assert.Equal([new PromptProgress(0, 9_000, 0), new Error(ErrorClass.Transient, "AG1-PRV-021")], await ended.WaitAsync(Ct));
    }

    [Fact]
    public async Task Once_content_began_silence_for_the_idle_wait_ends_the_answer()
    {
        var time = new FakeTimeProvider();
        ProviderProfile profile = ProviderProfile.LocalDefault with { PrefillTimeoutMs = 10_000, IdleTimeoutMs = 2_000 };
        using var silent = new GatedStream(Encoding.UTF8.GetBytes(Call0));
        Task<List<ModelEvent>> ended = CollectAsync(new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(silent))), profile, time);
        await WaitingAsync(silent, ended);
        time.Advance(TimeSpan.FromMilliseconds(2_000));

        Assert.Equal([new ToolCallStart("a", "ls"), new Error(ErrorClass.Transient, "AG1-PRV-021")], await ended.WaitAsync(Ct));
    }

    [Fact]
    public async Task The_caller_s_cancellation_is_not_an_error_it_propagates()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var silent = new GatedStream(Encoding.UTF8.GetBytes(Text));
        Task<List<ModelEvent>> reading = CollectAsync(new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(silent))), cancel: cancel.Token);
        await WaitingAsync(silent, reading);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
    }

    [Theory]
    [InlineData("data: not json\n\n")]
    [InlineData("data: [1]\n\n")]
    [InlineData("data: {\"choices\":{}}\n\n")]
    [InlineData("data: {\"choices\":[1]}\n\n")]
    [InlineData("data: {\"choices\":[{\"index\":1,\"delta\":{\"content\":\"y\"}}]}\n\n")]
    [InlineData("data: {\"choices\":[{\"index\":0,\"delta\":\"y\"}]}\n\n")]
    [InlineData("data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":5}}]}\n\n")]
    [InlineData("data: {\"choices\":[{\"index\":0,\"delta\":{\"reasoning_content\":true}}]}\n\n")]
    [InlineData("data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":{}}}]}\n\n")]
    [InlineData("data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[1]}}]}\n\n")]
    [InlineData("data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"name\":\"ls\"}}]}}]}\n\n")]
    [InlineData("data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"a\",\"function\":{\"arguments\":\"{}\"}}]}}]}\n\n")]
    [InlineData("data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":1,\"id\":\"a\",\"function\":{\"name\":\"ls\"}}]}}]}\n\n")]
    [InlineData("data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"a\",\"function\":\"ls\"}]}}]}\n\n")]
    [InlineData("data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"a\",\"function\":{\"name\":\"ls\",\"arguments\":{}}}]}}]}\n\n")]
    [InlineData(Call0 + "data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"b\",\"function\":{\"arguments\":\"{}\"}}]}}]}\n\n")]
    [InlineData(Call0 + "data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"name\":\"rm\",\"arguments\":\"{}\"}}]}}]}\n\n")]
    [InlineData(Call0 + "data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":-1,\"function\":{\"arguments\":\"{}\"}}]}}]}\n\n")]
    [InlineData(Finish + Text)]
    [InlineData("data: {\"choices\":[],\"usage\":[]}\n\n")]
    [InlineData("data: {\"choices\":[],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5}}\n\ndata: {\"choices\":[],\"usage\":{\"prompt_tokens\":9,\"completion_tokens\":5}}\n\n")]
    [InlineData("data: {\"choices\":[],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5}}\n\ndata: {\"choices\":[],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":4}}\n\n")]
    [InlineData("data: {\"choices\":[],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5,\"prompt_tokens_details\":{\"cached_tokens\":4}}}\n\ndata: {\"choices\":[],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5,\"prompt_tokens_details\":{\"cached_tokens\":3}}}\n\n")]
    [InlineData("data: {\"choices\":[],\"usage\":{\"prompt_tokens\":\"10\"}}\n\n")]
    [InlineData("data: {\"choices\":[],\"usage\":{\"completion_tokens\":99999999999}}\n\n")]
    public async Task A_chunk_that_does_not_fit_the_table_is_one_malformed_error_and_nothing_after_it(string after)
    {
        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Text + after + Finish + Done)));

        Assert.Equal(new Error(ErrorClass.External, "AG1-PRV-002"), events[^1]);
        Assert.Single(events.OfType<Error>());
        Assert.Empty(events.OfType<Stop>());
    }

    [Fact]
    public async Task A_finish_reason_that_is_not_a_string_is_malformed()
    {
        string finish = "data: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":5}]}\n\n";

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Text + finish + Done)));

        Assert.Equal([new TextDelta("x"), new Error(ErrorClass.External, "AG1-PRV-002")], events);
    }

    [Theory]
    [InlineData("{\"choices\":[{\"index\":0,\"delta\":{\"content\":\"x\"}}]}", true)]
    [InlineData("{\"choices\":[{\"index\":0,\"delta\":{\"reasoning_content\":\"x\"}}]}", true)]
    [InlineData("{\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"a\",\"function\":{\"name\":\"ls\"}}]}}]}", true)]
    [InlineData("{\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}]}", true)]
    [InlineData("{\"error\":{\"type\":\"server_error\"}}", true)]
    [InlineData("[DONE]", true)]
    [InlineData("{\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":\"\",\"reasoning_content\":null}}]}", false)]
    [InlineData("{\"choices\":[],\"usage\":{\"prompt_tokens\":3}}", false)]
    [InlineData("{}", false)]
    public void Content_begins_with_reasoning_text_a_call_a_finish_an_error_or_done_and_with_nothing_else(string data, bool began)
    {
        var events = new OpenAiEvents();

        events.Map(new SseEvent("message", data), []);

        Assert.Equal(began, events.Began);
    }

    [Theory]
    [InlineData("""{"error":{"type":"server_error","message":"invalid api key; rate limit; context size exceeded"}}""", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData("""{"error":{"message":"overloaded, retry later"}}""", "AG1-PRV-019", ErrorClass.External)]
    [InlineData("""{"error":"The server is overloaded."}""", "AG1-PRV-019", ErrorClass.External)]
    [InlineData("""{"error":{"type":"exceed_context_size_error"},"choices":[{"index":0,"delta":{"content":"y"}}]}""", "AG1-PRV-018", ErrorClass.Capacity)]
    public async Task An_error_chunk_ends_the_answer_classified_by_its_type_whatever_its_message_says(string chunk, string code, ErrorClass errorClass)
    {
        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Text + "data: " + chunk + "\n\n" + Finish + Done)));

        Assert.Equal(2, events.Count);
        Assert.Equal(new TextDelta("x"), events[0]);
        Error error = Assert.IsType<Error>(events[1]);
        Assert.Equal((errorClass, code), (error.Class, error.Code));

        // The words are kept to be shown (P3), whatever they say.
        using var parsed = System.Text.Json.JsonDocument.Parse(chunk);
        string? said = parsed.RootElement.GetProperty("error") is { ValueKind: System.Text.Json.JsonValueKind.Object } error2 && error2.TryGetProperty("message", out System.Text.Json.JsonElement words) ? words.GetString() : null;
        Assert.Equal(said, error.Message);
    }

    [Fact]
    public async Task Named_events_are_ignored_and_counted_and_nothing_is_read_after_done()
    {
        string body = "event: keepalive\ndata: {}\n\n" + Text + "event: metrics\ndata: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"hidden\"}}]}\n\n" + Finish + Done + "data: not json\n\n";

        (List<ModelEvent> events, int ignored) = await ConformanceTests.ReadAsync(Encoding.UTF8.GetBytes(body), static () => int.MaxValue);

        Assert.Equal([new TextDelta("x"), new Stop(StopReason.EndTurn)], events);
        Assert.Equal(2, ignored);
    }

    [Fact]
    public async Task Calls_are_assembled_by_index_and_the_finish_ends_them_all_in_order_whatever_its_reason()
    {
        string body = "data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"a\",\"function\":{\"name\":\"ls\"}},{\"index\":1,\"id\":\"b\",\"function\":{\"name\":\"read\",\"arguments\":\"{\\\"p\\\"\"}}]}}]}\n\n"
            + "data: {\"choices\":[{\"index\":0,\"delta\":{\"tool_calls\":[{\"index\":1,\"id\":\"\",\"function\":{\"name\":\"\",\"arguments\":\":1}\"}},{\"index\":0,\"function\":{\"arguments\":\"{}\"}}]}}]}\n\n"
            + "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"\",\"reasoning_content\":\"\"},\"finish_reason\":\"length\"}]}\n\n"
            + Done;

        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body)));

        Assert.Equal(
            [
                new ToolCallStart("a", "ls"), new ToolCallStart("b", "read"), new ToolCallArgsDelta("b", "{\"p\""),
                new ToolCallArgsDelta("b", ":1}"), new ToolCallArgsDelta("a", "{}"),
                new ToolCallEnd("a"), new ToolCallEnd("b"), new Stop(StopReason.MaxTokens),
            ],
            events);
    }

    [Fact]
    public void The_mapper_gives_one_error_at_most_maps_nothing_once_it_has_ended_and_says_when_content_began()
    {
        var events = new OpenAiEvents();
        var output = new List<ModelEvent>();
        events.Map(new SseEvent("message", "{\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":\"\"}}]}"), output);
        Assert.False(events.Began);
        events.Map(new SseEvent("message", "{\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}]}"), output);
        Assert.True(events.Began);

        events.Fail(output, ErrorCodes.ProviderTransient);
        events.Fail(output, ErrorCodes.ProviderRejected);
        events.End(output);
        events.Map(new SseEvent("message", "[DONE]"), output);
        events.Map(new SseEvent("other", "{}"), output);

        Assert.Equal([new Error(ErrorClass.Transient, "AG1-PRV-017")], output);
        Assert.True(events.Ended);
        Assert.Equal(0, events.Ignored);

        var done = new OpenAiEvents();
        done.Map(new SseEvent("message", "[DONE]"), output);
        Assert.True(done.Began);
    }

    [Fact]
    public void A_profile_of_another_protocol_or_an_invalid_one_and_a_trailing_answer_are_refused_before_anything_is_sent()
    {
        var egress = ScriptedEgress.Serving([]);
        var provider = new OpenAiCompatProvider(egress, new FakeTimeProvider());
        var prefill = new ModelRequest("s", [new UserMessage("Hi."), new AssistantMessage([new TextBlock("Sure")])], [], 10, ModelEffort.None);

        Assert.Equal(ErrorCodes.ProviderProfileInvalid, Assert.Throws<Ag1Exception>(() => provider.StreamAsync(Request, ProviderProfile.AnthropicDefault, Ct)).Code);
        Assert.Equal(ErrorCodes.ProviderProfileInvalid, Assert.Throws<Ag1Exception>(() => provider.StreamAsync(Request, ProviderProfile.LocalDefault with { Model = string.Empty }, Ct)).Code);
        Assert.Equal(ErrorCodes.ProviderRequestInvalid, Assert.Throws<Ag1Exception>(() => provider.StreamAsync(prefill, ProviderProfile.LocalDefault, Ct)).Code);
        Assert.Empty(egress.Sent);
        Assert.Throws<ArgumentNullException>(() => new OpenAiCompatProvider(null!, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new OpenAiCompatProvider(egress, null!));
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("tool_calls")]
    public async Task Explicit_refusal_text_takes_priority_over_a_normal_finish_and_any_proposed_call(string reason)
    {
        const string Refusal = "data: {\"choices\":[{\"index\":0,\"delta\":{\"refusal\":\"I cannot do that.\"}}]}\n\n";
        string finish = Finish.Replace("stop", reason, StringComparison.Ordinal);
        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Call0 + Refusal + finish + Done)));

        Assert.Contains(new TextDelta("I cannot do that."), events);
        Assert.Equal(new Stop(StopReason.Refusal), events[^1]);
    }

    [Fact]
    public async Task An_empty_refusal_field_does_not_hide_an_answer()
    {
        const string Answer = "data: {\"choices\":[{\"index\":0,\"delta\":{\"refusal\":\"\",\"content\":\"x\"}}]}\n\n";
        List<ModelEvent> events = await CollectAsync(ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Answer + Finish + Done)));

        Assert.Equal([new TextDelta("x"), new Stop(StopReason.EndTurn)], events);
    }

    [Fact]
    public async Task The_provider_sends_the_built_request_and_streams_the_answer()
    {
        var egress = ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Role + Text + Finish + Done));

        List<ModelEvent> events = await CollectAsync(egress);

        Assert.Equal([new TextDelta("x"), new Stop(StopReason.EndTurn)], events);
        EgressRequest sent = Assert.Single(egress.Sent);
        Assert.Equal(OpenAiRequest.Body(Request, ProviderProfile.LocalDefault), sent.Body!.Value.ToArray());
        Assert.Equal("http://127.0.0.1:8080/v1/chat/completions", sent.Uri.AbsoluteUri);
    }

    [Fact]
    public async Task The_first_event_names_the_body_that_left_by_its_digest_and_a_refused_request_names_none()
    {
        // Audit 2026-12-02, V15: the journal records the digest of the wire body with the answer.
        var egress = ScriptedEgress.Serving(Encoding.UTF8.GetBytes(Role + Text + Finish + Done));
        var provider = new OpenAiCompatProvider(egress, new FakeTimeProvider());
        var events = new List<ModelEvent>();
        await foreach (ModelEvent one in provider.StreamAsync(Request, ProviderProfile.LocalDefault, Ct))
        {
            events.Add(one);
        }

        byte[] body = OpenAiRequest.Body(Request, ProviderProfile.LocalDefault);
        Assert.Equal(new RequestSent(Ag1.Domain.Primitives.Sha256Digest.Compute(body).ToString(), body.Length), events[0]);
        Assert.Single(events.OfType<RequestSent>());

        var refused = ScriptedEgress.Serving(Encoding.UTF8.GetBytes("{\"error\":{\"type\":\"rate_limit_error\"}}"), status: 429, contentType: "application/json");
        var failed = new List<ModelEvent>();
        await foreach (ModelEvent one in new OpenAiCompatProvider(refused, new FakeTimeProvider()).StreamAsync(Request, ProviderProfile.LocalDefault, Ct))
        {
            failed.Add(one);
        }

        Assert.Empty(failed.OfType<RequestSent>());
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

    internal static async Task<List<ModelEvent>> CollectAsync(ScriptedEgress egress, ProviderProfile? profile = null, TimeProvider? time = null, CancellationToken? cancel = null)
    {
        var provider = new OpenAiCompatProvider(egress, time ?? new FakeTimeProvider());
        var events = new List<ModelEvent>();
        await foreach (ModelEvent one in provider.StreamAsync(Request, profile ?? ProviderProfile.LocalDefault, cancel ?? Ct))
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
