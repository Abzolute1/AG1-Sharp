using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// Design spec P3.4 contract 6: how a turn ends — by the model, at the request limit, or by a failure of the
/// provider — and what becomes of calls that never were operations.
/// </summary>
public sealed class TurnEndTests
{
    private const string Read = """{"path":"notes.txt"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_turn_stops_at_the_request_limit()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", Read)), ModelScript.Call(("c2", "read", Read)), ModelScript.Call(("c3", "read", Read)), ModelScript.Say("Never asked for."));
        bench.Tools.Files["notes.txt"] = "alpha\n";
        bench.Options = bench.Options with { MaxRequestsPerTurn = 3 };
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal((TurnOutcome.RequestLimit, 3), (result.Outcome, result.Requests));
        Assert.Equal(3, bench.Tools.ToolCalls.Count);
    }

    [Fact]
    public async Task A_plain_turn_has_no_cap_on_its_model_requests_and_runs_until_the_model_is_done()
    {
        // Row D-P8-122 (the owner, 2026-12-05: "I need to use goal or else it has a cap on turns?"): no cap unless the options set one.
        const int Calls = 60;
        IReadOnlyList<ModelEvent>[] answers =
        [
            .. Enumerable.Range(1, Calls).Select(static number => ModelScript.Call(("c" + number.ToString(System.Globalization.CultureInfo.InvariantCulture), "read", Read))),
            ModelScript.Say("Read it sixty times."),
        ];
        await using KernelBench bench = await KernelBench.CreateAsync(answers);
        bench.Tools.Files["notes.txt"] = "alpha\n";
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Null(new KernelOptions(default).MaxRequestsPerTurn);
        Assert.Equal((TurnOutcome.EndTurn, Calls + 1, "Read it sixty times."), (result.Outcome, result.Requests, result.FinalText));
        Assert.Equal(Calls, bench.Tools.ToolCalls.Count);
        Assert.Equal(new TurnEnded(result.TurnId, TurnOutcome.EndTurn), (await bench.EventsAsync(session.SessionId))[^1]);
    }

    [Theory]
    [InlineData(StopReason.MaxTokens, TurnOutcome.MaxTokens)]
    [InlineData(StopReason.Refusal, TurnOutcome.Refusal)]
    [InlineData(StopReason.EndTurn, TurnOutcome.EndTurn)]
    public async Task A_turn_ends_as_the_model_stopped(StopReason stop, TurnOutcome outcome)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.End(stop, "as far as I got"));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((outcome, 1, "as far as I got", null), (result.Outcome, result.Requests, result.FinalText, result.Error));
        Assert.Equal(stop, events.OfType<TurnModelResponded>().Single().Stop);
        Assert.Equal(new TurnEnded(result.TurnId, outcome), events[^1]);
    }

    [Fact]
    public async Task A_paused_answer_is_continued_with_another_request()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.End(StopReason.PauseTurn, "Thinking it over."), ModelScript.Say("Done."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal((TurnOutcome.EndTurn, 2, "Done."), (result.Outcome, result.Requests, result.FinalText));
        // The paused answer stands after the tail it was written after (audit 2026-12-02, V1).
        Assert.IsType<TailMessage>(bench.Model.Requests[1].Messages[1]);
        Assert.IsType<AssistantMessage>(bench.Model.Requests[1].Messages[2]);
    }

    [Fact]
    public async Task An_answer_cut_off_inside_a_tool_call_runs_its_complete_calls_tells_the_model_to_write_in_parts_and_goes_on()
    {
        // Audit 2026-12-02 G5: the complete call before the cut runs; the one the limit cut runs not, whatever its arguments look like.
        const string Write = """{"path":"big.txt","content":"the first ten thousand lines","expectedSha256":"absent"}""";
        IReadOnlyList<ModelEvent> cutOff =
        [
            new ToolCallStart("c1", "read"), new ToolCallArgsDelta("c1", Read), new ToolCallEnd("c1"),
            new ToolCallStart("c2", "write"), new ToolCallArgsDelta("c2", Write), new ToolCallEnd("c2"), new Stop(StopReason.MaxTokens),
        ];
        await using KernelBench bench = await KernelBench.CreateAsync(cutOff, ModelScript.Say("I will write it in parts."));
        bench.Tools.Files["notes.txt"] = "alpha\n";
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal((TurnOutcome.EndTurn, 2, "I will write it in parts."), (result.Outcome, result.Requests, result.FinalText));
        Assert.Equal(["read"], bench.Tools.ToolCalls.Select(static call => call.Tool), StringComparer.Ordinal);
        Assert.Empty(bench.Presenter.Shown);
        IReadOnlyList<ToolResultMessage> told = bench.Model.Requests[1].ToolResults();
        Assert.False(told[0].IsError);
        Assert.True(told[1].IsError);
        Assert.Contains(
            RequestText.ErrorLine(ErrorCodes.ToolCallCutOff, $"Your answer reached its output limit of {bench.Options.MaxOutputTokens} tokens while this write call was being written, so the call was cut off and not run. Make the change in smaller parts"),
            told[1].Content,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Answers_cut_off_inside_a_call_three_times_in_a_row_end_the_turn_at_the_output_limit()
    {
        IReadOnlyList<ModelEvent> cutOff = [new ToolCallStart("c1", "write"), new ToolCallArgsDelta("c1", """{"path":"big.txt","content":"aaa"""), new ToolCallEnd("c1"), new Stop(StopReason.MaxTokens)];
        await using KernelBench bench = await KernelBench.CreateAsync(cutOff, cutOff, cutOff, ModelScript.Say("Never asked for."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal((TurnOutcome.MaxTokens, 3), (result.Outcome, result.Requests));
        Assert.Empty(bench.Tools.Calls);
        Assert.Equal(3, bench.Model.Requests.Count);
    }

    [Theory]
    [InlineData(StopReason.EndTurn)]
    [InlineData(StopReason.MaxTokens)]
    public async Task Complete_calls_run_whatever_the_answer_stopped_for_and_the_model_sees_their_results(StopReason stop)
    {
        // Audit 2026-12-02 K8: llama.cpp ends an answer with complete tool calls as "stop".
        IReadOnlyList<ModelEvent> answer = [new ToolCallStart("call_0", "read"), new ToolCallArgsDelta("call_0", Read), new ToolCallEnd("call_0"), new TextDelta("Reading."), new Stop(stop)];
        await using KernelBench bench = await KernelBench.CreateAsync(answer, ModelScript.Say("It says alpha."));
        bench.Tools.Files["notes.txt"] = "alpha\n";
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal((TurnOutcome.EndTurn, 2, "It says alpha."), (result.Outcome, result.Requests, result.FinalText));
        Assert.Single(bench.Tools.ToolCalls);
        Assert.Contains("alpha", Assert.Single(bench.Model.Requests[1].ToolResults()).Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_calls_of_a_refusal_never_run()
    {
        IReadOnlyList<ModelEvent> refused = [new ToolCallStart("c1", "read"), new ToolCallArgsDelta("c1", Read), new ToolCallEnd("c1"), new Stop(StopReason.Refusal)];
        await using KernelBench bench = await KernelBench.CreateAsync(refused, ModelScript.Say("Next."));
        bench.Tools.Files["notes.txt"] = "alpha\n";
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);
        await session.PromptAsync("go on", Ct);

        Assert.Equal(TurnOutcome.Refusal, result.Outcome);
        Assert.Empty(bench.Tools.Calls);
        Assert.Contains(RequestText.ErrorLine(ErrorCodes.ToolNotRun, "This call was not run"), bench.Model.Requests[1].ToolResults().Single().Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_response_without_a_stop_event_fails_the_turn_and_the_session_goes_on()
    {
        await using KernelBench bench = await KernelBench.CreateAsync([new TextDelta("half an ans")], ModelScript.Say("Recovered."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult failed = await session.PromptAsync("first", Ct);
        TurnResult next = await session.PromptAsync("second", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderStreamIncomplete), (failed.Outcome, failed.Error));
        Assert.Equal((TurnOutcome.EndTurn, "Recovered."), (next.Outcome, next.FinalText));
        Assert.Single(events.OfType<TurnModelResponded>());
        Assert.Equal(2, events.OfType<TurnModelRequested>().Count());

        // The half answer is in no history, nor the tail of its request, which no answer followed: the next request holds the
        // two prompts and the live tail.
        Assert.Equal(3, bench.Model.Requests[1].Messages.Count);
        Assert.All(bench.Model.Requests[1].Messages.Take(2), static message => Assert.IsType<UserMessage>(message));
        Assert.IsType<TailMessage>(bench.Model.Requests[1].Messages[^1]);
    }

    [Theory]
    [InlineData("AG1-PRV-099", "AG1-PRV-099")]
    [InlineData("the provider is unhappy", "AG1-PRV-002")]
    public async Task A_provider_error_fails_the_turn_with_a_well_formed_code(string reported, string expected)
    {
        await using KernelBench bench = await KernelBench.CreateAsync([new TextDelta("so far"), new Error(ErrorClass.External, reported)]);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal((TurnOutcome.Failed, expected), (result.Outcome, result.Error?.Value));
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<TurnModelResponded>());
    }

    [Fact]
    public async Task A_stop_for_a_tool_call_without_one_fails_the_turn()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.End(StopReason.ToolUse, "I will call a tool."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderResponseMalformed), (result.Outcome, result.Error));
    }

    [Fact]
    public async Task A_model_with_nothing_more_to_say_fails_the_turn()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "read", Read)));
        bench.Tools.Files["notes.txt"] = "alpha\n";
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.TranscriptExhausted, 1), (result.Outcome, result.Error, result.Requests));
    }

    [Fact]
    public async Task Calls_that_fail_the_schema_or_name_no_tool_become_no_operation()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", """{"path":7}"""), ("c2", "nope", "{}"), ("c3", "read", "not json at all"), ("c4", "read", """{"path":"notes.txt","extra":true}""")),
            ModelScript.Say("Sorry."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        IReadOnlyList<ToolResultMessage> told = bench.Model.Requests[1].ToolResults();
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<OpProposed>());
        Assert.Empty(bench.Tools.Calls);
        Assert.All(told, static result => Assert.True(result.IsError));
        Assert.Equal(
            [ErrorCodes.ToolArgumentsInvalid.Value, ErrorCodes.ToolUnknown.Value, ErrorCodes.ToolArgumentsInvalid.Value, ErrorCodes.ToolArgumentsInvalid.Value],
            told.Select(static result => result.Content[(result.Content.IndexOf('(', StringComparison.Ordinal) + 1)..result.Content.IndexOf(')', StringComparison.Ordinal)]),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_tool_that_fails_is_told_to_the_model_as_an_error_and_the_turn_goes_on()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "read", """{"path":"missing.txt"}""")), ModelScript.Say("It is not there."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        ToolResultMessage told = bench.Model.Requests[1].ToolResults().Single();
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal(ErrorCodes.PathNotFound.Value, (await bench.EventsAsync(session.SessionId)).OfType<OpFailed>().Single().ErrorCode);
        Assert.True(told.IsError);
        Assert.Contains($"({ErrorCodes.PathNotFound.Value})", told.Content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n")]
    public async Task An_empty_prompt_is_refused_and_starts_no_turn(string prompt)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Never."));
        SessionActor session = await bench.StartSessionAsync();

        MalformedValueException refused = await Assert.ThrowsAsync<MalformedValueException>(() => session.PromptAsync(prompt, Ct));

        Assert.Equal(ErrorCodes.TextMalformed, refused.Code);
        Assert.Equal([EventTypes.SessionCreated], await bench.TypesAsync(session.SessionId), StringComparer.Ordinal);
        Assert.Empty(bench.Model.Requests);
    }

    [Fact]
    public async Task The_models_text_reaches_the_observer_as_it_arrives()
    {
        await using KernelBench bench = await KernelBench.CreateAsync([new TextDelta("Hel"), new TextDelta("lo."), new Stop(StopReason.EndTurn)]);
        var observer = new RecordingObserver();
        bench.Observer = observer;
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal("Hello.", result.FinalText);
        Assert.Equal([(session.SessionId, result.TurnId, "Hel"), (session.SessionId, result.TurnId, "lo.")], observer.Heard);
    }

    [Fact]
    public async Task Each_timing_reaches_the_observer_and_the_stored_response_keeps_only_the_latest_where_the_first_came()
    {
        Timing first = new(7_252, 18_530_290, 1, 0);
        Timing second = new(7_252, 18_530_290, 140, 3_100_000);
        Timing last = new(7_252, 18_530_290, 285, 6_336_020);
        await using KernelBench bench = await KernelBench.CreateAsync(
            [new ThinkingDelta("Plan."), first, new TextDelta("Hel"), second, new TextDelta("lo."), last, new Usage(Input: 7_256, Output: 285), new Stop(StopReason.EndTurn)]);
        var observer = new RecordingObserver();
        bench.Observer = observer;
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal("Hello.", result.FinalText);
        Assert.Equal([first, second, last], observer.Timings);
        TurnModelResponded responded = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TurnModelResponded>());
        Stream content = await bench.Ports.Blobs.OpenReadAsync(responded.Response, Ct);
        await using (content)
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, Ct);
            Assert.Equal(
                [new ThinkingDelta("Plan."), last, new TextDelta("Hel"), new TextDelta("lo."), new Usage(7_256, 285), new Stop(StopReason.EndTurn)],
                ModelCodec.DecodeEvents(buffer.ToArray()));
        }
    }

    [Fact]
    public async Task Each_tool_call_and_what_became_of_it_reaches_the_observer()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", """{"limit":5,"path":"notes.txt"}"""), ("c2", "shell", """{"command":"Get-ChildItem"}"""), ("c3", "nope", "{}")),
            ModelScript.Say("Done."));
        var observer = new RecordingObserver();
        bench.Observer = observer;
        bench.Tools.Files["notes.txt"] = "alpha\n";
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        Assert.Equal(["read notes.txt", "read ok", "shell Get-ChildItem", "shell failed", "nope ", "nope failed"], observer.Tools, StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_shell_call_s_description_reaches_the_observer_as_one_bounded_line_and_no_other_tool_s_does()
    {
        string longer = new('a', 260);
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(
                ("c1", "shell", """{"command":"Get-ChildItem","description":"List the files\nof the root."}"""),
                ("c2", "shell", "{\"command\":\"dir\",\"description\":\"" + longer + "\"}"),
                ("c3", "shell", """{"command":"cd","description":"  "}"""),
                ("c4", "read", """{"path":"notes.txt","description":"not a shell call"}""")),
            ModelScript.Say("Done."));
        var observer = new RecordingObserver();
        bench.Observer = observer;
        bench.Tools.Files["notes.txt"] = "alpha\n";
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        string[] calls = [.. observer.Tools.Where(static line => !line.EndsWith(" ok", StringComparison.Ordinal) && !line.EndsWith(" failed", StringComparison.Ordinal))];
        // A description over the schema's 200 characters makes the call one the catalog refuses (no summary), and is still shown cut.
        Assert.Equal(["shell Get-ChildItem | List the files of the root.", "shell  | " + longer[..200], "shell cd", "read "], calls, StringComparer.Ordinal);
    }
}
