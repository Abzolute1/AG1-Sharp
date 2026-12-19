using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Kernel.Context;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Context.CompactionTests;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// What a summarising compaction refuses and survives (design spec P4.4 contract 13, AC-4.16, AC-4.28; plan
/// revision 48, C4 to C10, R1, R2): a summary that leaves an open item out, copies the system prompt, names a file that
/// is not there or saves too little is rejected and asked for once more, then the harness's checkpoint stands; a policy
/// change after the reservation, or a stream that advanced, abandons it; the summary is read back after a restart; a
/// provider's context overflow compacts and asks again; a request under its target never compacts.
/// </summary>
public sealed class CompactionRejectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Instruction(ModelRequest request) => ((UserMessage)request.Messages[^1]).Text;

    [Fact]
    public async Task A_summary_that_leaves_an_open_item_out_is_asked_for_again_and_the_second_stands()
    {
        string todo = string.Empty;
        var model = new CompactingModel(
            (_, attempt) => attempt == 0 ? Summary("Forgot the todo.") : Summary("Read the files.", "\"" + todo + "\""),
            [_ => Call("todo", """{"op":"add","text":"Read every file."}"""), requests => { todo = ReactiveModel.Ids(requests[^1], "tdo")[0]; return Call("read", """{"path":"a.txt"}"""); }, .. Reads("b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.True(model.Summaries.Count >= 2);
        Assert.Contains($"Your previous summary was rejected: these open items are named neither in openItems nor in evidenceRefs: {todo}", Instruction(model.Summaries[1]), StringComparison.Ordinal);
        Assert.Contains(todo, Instruction(model.Summaries[0]), StringComparison.Ordinal);

        // The instruction names the item by the short id the model was shown.
        Assert.Equal("t1", todo);
        Assert.Contains("every id that is still open: t1.", Instruction(model.Summaries[0]), StringComparison.Ordinal);

        // No reservation for the rejected summary: the first activation is the second summary's (R2).
        Assert.Empty(events.OfType<CompactionAbandoned>());
        ArtifactRecorded first = events.OfType<ArtifactRecorded>().First(static artifact => string.Equals(artifact.Selector, "summary", StringComparison.Ordinal));
        Assert.Equal(first.ArtifactId, events.OfType<CompactionActivated>().First().SummaryRef);
        Assert.Equal("submit_summary", first.Tool);
    }

    /// <summary>The first 250 characters of the tail of the last request that was not a summary request, as JSON string text.</summary>
    private static string TailOf(CompactingModel model)
    {
        string tail = ((TailMessage)model.Requests.Last(static request => !CompactingModel.IsSummaryRequest(request)).Messages[^1]).Text;
        Assert.True(tail.Length >= 250, tail.Length + " characters of tail");
        return tail[..250];
    }

    private static string Escape(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);

    [Fact]
    public async Task A_summary_that_restates_the_work_s_own_state_from_the_tail_stands_and_one_that_copies_the_system_prompt_does_not()
    {
        // Audit of 2026-12-02, G13: the tail carries the objective and the focus verbatim, and a good summary restates
        // them. Only what speaks with the harness's authority, the system prompt and the harness's state, is no copy to make.
        CompactingModel? model = null;
        model = new CompactingModel(
            (_, attempt) => attempt == 0 ? Summary(Escape(TailOf(model!))) : Summary("Later."),
            [
                _ => Call("task_state", """{"op":"set_focus","objective":"Read every file of the workspace and say what each one holds, one line per file, in the order they were read.","next_action":"Read a.txt, then b.txt, then c.txt, then d.txt."}"""),
                .. Reads("a.txt", "b.txt", "c.txt", "d.txt"),
                _ => ModelScript.Say("Done."),
            ]);
        await using KernelBench bench = await BenchAsync(model, goal: true);

        // task_state is shown with a goal (row D-P8-102); the focus it sets is what the tail carries here, so every tool is shown.
        bench.ShowEveryTool();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ArtifactRecorded first = events.OfType<ArtifactRecorded>().First(static artifact => string.Equals(artifact.Selector, "summary", StringComparison.Ordinal));
        Assert.Equal("submit_summary", first.Tool);
        Assert.DoesNotContain("Your previous summary was rejected", Instruction(model.Summaries[0]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_harness_checkpoint_carries_the_focus_the_open_todo_items_and_the_active_task_state()
    {
        // Audit G13: when no summary stands, the checkpoint is built from the work's own records, not left nearly empty.
        var model = new CompactingModel(
            (_, _) => ModelScript.Say("I will not summarise."),
            [
                _ => Call("task_state", """{"op":"set_focus","objective":"Read the files.","phase":"reading","next_action":"Read d.txt next."}"""),
                _ => Call("todo", """{"op":"add","text":"Say what c.txt holds."}"""),
                _ => Call("task_state", """{"op":"add","kind":"decision","statement":"Read the files in name order.","reason":"Stable output."}"""),
                .. Reads("a.txt", "b.txt", "c.txt", "d.txt"),
                _ => ModelScript.Say("Done."),
            ]);
        await using KernelBench bench = await BenchAsync(model, goal: true);

        // task_state is shown with a goal (row D-P8-102); this checkpoint is the harness's own, so every tool is shown here.
        bench.ShowEveryTool();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        string marker = model.Requests.SelectMany(static request => request.Messages.OfType<UserMessage>())
            .First(static message => message.Text.Contains("summarised below by the harness, from the journal's records", StringComparison.Ordinal)).Text;
        Assert.Contains("state: phase: reading", marker, StringComparison.Ordinal);
        Assert.Contains("next: Read d.txt next.", marker, StringComparison.Ordinal);
        Assert.Contains("[open] Say what c.txt holds.", marker, StringComparison.Ordinal);
        Assert.Contains("[decision] Read the files in name order.", marker, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("copy")]
    [InlineData("large")]
    [InlineData("file")]
    [InlineData("none")]
    public async Task Two_rejected_summaries_leave_the_harness_checkpoint_and_each_rejection_names_its_reason(string fault)
    {
        string copied = SystemPrompt.Text[..400].Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
        CompactingModel? model = null;
        IReadOnlyList<ModelEvent> Bad() => fault switch
        {
            "copy" => Summary(copied),
            "large" => Call("submit_summary", "{\"objective\":\"" + new string('x', 2_000) + "\",\"currentState\":\"Reading the files.\",\"nextSteps\":[],\"failedApproaches\":[],\"decisions\":[" + string.Join(',', Enumerable.Repeat("\"" + new string('y', 600) + "\"", 50)) + "],\"openItems\":[],\"fileRefs\":[],\"evidenceRefs\":[]}"),
            "file" => Call("submit_summary", """{"objective":"Read.","currentState":"Read.","nextSteps":[],"failedApproaches":[],"decisions":[],"openItems":[],"fileRefs":["nowhere.txt"],"evidenceRefs":[]}"""),
            _ => ModelScript.Say("I will not summarise."),
        };
        model = new CompactingModel((_, attempt) => attempt < 2 ? Bad() : Summary("Later."), [.. Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        string reason = fault switch
        {
            "copy" => "it copies 200 or more characters of the system prompt",
            "large" => "it would not shorten the request by at least max(1,024 tokens, 20 %)",
            "file" => "these files are not in the workspace: nowhere.txt",
            _ => "you did not call submit_summary",
        };
        Assert.Contains("Your previous summary was rejected: " + reason, Instruction(model.Summaries[1]), StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ArtifactRecorded checkpoint = events.OfType<ArtifactRecorded>().First(static artifact => string.Equals(artifact.Selector, "summary", StringComparison.Ordinal));
        Assert.Equal("compaction.checkpoint", checkpoint.Tool);
        Assert.Equal(checkpoint.ArtifactId, events.OfType<CompactionActivated>().First().SummaryRef);
        Assert.Contains(model.Requests, static request => request.Messages.OfType<UserMessage>().Any(static message => message.Text.Contains("summarised below by the harness, from the journal's records", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_range_of_files_is_refused_as_files_that_are_not_there_and_the_retry_is_told_the_shape_of_a_file_reference()
    {
        // A live run (2026-12-03): the model wrote "a.txt to d.txt" where it meant four files that exist. The check stays as strict as it was;
        // the retry is told that each item is one path, and the second summary, written so, stands.
        IReadOnlyList<ModelEvent> Ranged() => Call("submit_summary", """{"objective":"Read the files.","currentState":"Reading the files.","nextSteps":[],"failedApproaches":[],"decisions":["Read the files one by one."],"openItems":[],"fileRefs":["a.txt to d.txt"],"evidenceRefs":[]}""");
        var model = new CompactingModel((_, attempt) => attempt == 0 ? Ranged() : Summary("Read the files."), [.. Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        Assert.True(model.Summaries.Count >= 2);
        string retry = Instruction(model.Summaries[1]);
        Assert.Contains("Your previous summary was rejected: these files are not in the workspace: a.txt to d.txt " + Kernel.Context.Compaction.Compactor.FileRefShape, retry, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ArtifactRecorded summary = events.OfType<ArtifactRecorded>().First(static artifact => string.Equals(artifact.Selector, "summary", StringComparison.Ordinal));
        Assert.Equal("submit_summary", summary.Tool);
        Assert.Equal(summary.ArtifactId, events.OfType<CompactionActivated>().First().SummaryRef);
    }

    [Fact]
    public async Task A_file_reference_in_the_workspace_s_own_notation_or_with_its_digest_names_the_file_and_the_summary_stands()
    {
        // A live run (2026-12-04): fileRefs written as ws:/notes/01.txt, the notation every tool's path takes, rejected the summary, and one
        // refused path failed the check of every other file with it.
        IReadOnlyList<ModelEvent> Noted() => Call("submit_summary", """{"objective":"Read the files.","currentState":"Reading the files.","nextSteps":[],"failedApproaches":[],"decisions":["Read the files one by one."],"openItems":[],"fileRefs":["ws:/a.txt","./b.txt","file:c.txt@sha256:6b86b273ff34fce19d6b804eff5a3f5747ada4eaa22f1d49c01e52ddb7875b4b"],"evidenceRefs":[]}""");
        var model = new CompactingModel((_, _) => Noted(), [.. Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.NotEmpty(model.Summaries);
        Assert.All(model.Summaries, static asked => Assert.DoesNotContain("Your previous summary was rejected", Instruction(asked), StringComparison.Ordinal));
        Assert.All(events.OfType<ArtifactRecorded>().Where(static artifact => string.Equals(artifact.Selector, "summary", StringComparison.Ordinal)), static summary => Assert.Equal("submit_summary", summary.Tool));
    }

    [Fact]
    public async Task A_refused_path_among_the_files_is_named_alone_and_the_files_that_are_there_still_count()
    {
        IReadOnlyList<ModelEvent> Mixed() => Call("submit_summary", """{"objective":"Read the files.","currentState":"Reading the files.","nextSteps":[],"failedApproaches":[],"decisions":["Read the files one by one."],"openItems":[],"fileRefs":["a.txt","C:/elsewhere/b.txt"],"evidenceRefs":[]}""");
        var model = new CompactingModel((_, attempt) => attempt == 0 ? Mixed() : Summary("Read the files."), [.. Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        Assert.True(model.Summaries.Count >= 2);
        Assert.Contains("Your previous summary was rejected: these files are not in the workspace: C:/elsewhere/b.txt " + Kernel.Context.Compaction.Compactor.FileRefShape, Instruction(model.Summaries[1]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_checkpoint_after_an_accepted_summary_carries_over_what_that_summary_kept()
    {
        // A live run (2026-12-04): the second compaction's summaries were both rejected, and the harness's checkpoint, built from the
        // session's records alone, dropped the release name only the first summary still held; the model then made one up.
        var model = new CompactingModel(
            (_, attempt) => attempt == 0
                ? Call("submit_summary", """{"objective":"Add up the files.","currentState":"The release name HERON-7 is noted.","nextSteps":["Read the rest."],"failedApproaches":["Reading all at once."],"decisions":["The release name is HERON-7."],"openItems":[],"fileRefs":["a.txt"],"evidenceRefs":[]}""")
                : ModelScript.Say("I will not summarise."),
            [.. Reads("a.txt", "b.txt", "c.txt", "d.txt", "a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Add up the files.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        string[] tools = [.. events.OfType<CompactionActivated>().Select(activated => events.OfType<ArtifactRecorded>().Single(artifact => artifact.ArtifactId == activated.SummaryRef).Tool)];
        Assert.True(tools is ["submit_summary", "compaction.checkpoint", ..], string.Join(", ", tools));
        string marker = model.Requests.SelectMany(static request => request.Messages.OfType<UserMessage>())
            .First(static message => message.Text.Contains("summarised below by the harness, from the journal's records", StringComparison.Ordinal)).Text;
        Assert.Contains("objective: Add up the files.", marker, StringComparison.Ordinal);
        Assert.Contains("state: as the summary before this one had it: The release name HERON-7 is noted.", marker, StringComparison.Ordinal);
        Assert.Contains("next: Read the rest.", marker, StringComparison.Ordinal);
        Assert.Contains("failed approach: Reading all at once.", marker, StringComparison.Ordinal);
        Assert.Contains("decision: The release name is HERON-7.", marker, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_policy_change_or_a_stream_that_advanced_after_the_reservation_abandons_the_compaction(bool advance)
    {
        var model = new CompactingModel((_, _) => Summary("Read the files."), [.. Reads("a.txt", "b.txt", "c.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await BenchAsync(model);
        SessionActor? session = null;
        bool done = false;
        bench.WrapWriter = writer => new InterceptingWriter(writer, async batch =>
        {
            if (!done && batch.Events.Any(static one => string.Equals(one.Type, EventTypes.CompactionReserved, StringComparison.Ordinal)))
            {
                done = true;
                if (advance)
                {
                    await bench.AppendToSessionAsync(session!.SessionId, new SessionTainted("test"));
                }
                else
                {
                    await bench.SetModeAsync(Domain.Policy.SessionMode.Interactive);
                }
            }
        });
        session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        CompactionAbandoned abandoned = events.OfType<CompactionAbandoned>().First();
        Assert.Equal(advance ? "the session advanced since the compaction was reserved" : "the policy changed since the compaction was reserved", abandoned.Reason);
        Assert.Equal(abandoned.CompactionId, events.OfType<CompactionReserved>().First().CompactionId);
        Assert.DoesNotContain(events.OfType<CompactionActivated>(), activated => activated.CompactionId == abandoned.CompactionId);
    }

    [Fact]
    public async Task A_summary_whose_session_advanced_while_it_was_written_is_dropped_before_any_reservation()
    {
        var model = new CompactingModel(
            (request, _) => Summary("Read the files.", string.Join(',', System.Text.RegularExpressions.Regex.Matches(Instruction(request), "[a-z]{3}_[0-9a-f]{32}", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)).Select(static match => "\"" + match.Value + "\""))),
            [.. Reads("a.txt", "b.txt", "c.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await BenchAsync(model, goal: true);
        bench.Options = bench.Options with { Metered = new Domain.Providers.Pricing.MeteredModel("p", "m", null) };
        SessionActor? session = null;
        bool done = false;

        // Under a goal the summary request's reservation is a batch of its own: the session advances right after it (R1).
        bench.WrapWriter = writer => new InterceptingWriter(writer, async batch =>
        {
            if (!done && batch.Events is [{ Type: EventTypes.BudgetReserved }])
            {
                done = true;
                await bench.AppendToSessionAsync(session!.SessionId, new SessionTainted("test"));
            }
        });
        session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new Ag1.Kernel.Goals.GoalSpec("Read the files", [], GoalMode.Direct), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.NotEmpty(model.Summaries);
        Assert.Equal(model.Summaries.Count, events.OfType<ModelUsageRecorded>().Count(static usage => usage.Source == ModelUsageSource.Summary));
        int advanced = Index(events, static payload => payload is SessionTainted);
        // Up to the next request, or the next summary request's reservation: with the trigger of R7 (audit 2026-12-02, X7) a request that
        // needed a summary does not fit without one, so the turn that follows asks for a summary of its own before it requests anything.
        int nextRequest = events.Select((payload, index) => (payload, index)).FirstOrDefault(pair => pair.index > advanced && pair.payload is TurnModelRequested or BudgetReserved, (null!, events.Count)).index;
        Assert.DoesNotContain(events.Skip(advanced).Take(nextRequest - advanced), static payload => payload is CompactionReserved or ArtifactRecorded { Selector: "summary" });
        Assert.True(done);
    }

    [Fact]
    public async Task The_summary_is_read_back_after_a_restart()
    {
        var model = new CompactingModel((_, _) => Summary("Read the files."), [.. Reads("a.txt", "b.txt", "c.txt"), _ => ModelScript.Say("Done."), _ => ModelScript.Say("Again.")]);
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Read the files.", Ct);
        string before = ((UserMessage)model.Requests[^1].Messages[0]).Text;

        await bench.CrashAndRestartAsync();
        bench.ModelOverride = model;
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("Once more.", Ct);

        Assert.Contains("summarised below", before, StringComparison.Ordinal);
        Assert.Equal(before, ((UserMessage)model.Requests[^1].Messages[0]).Text);
    }

    /// <summary>A session that reads five files, the big one first, in a window of 60,000 tokens; <paramref name="after"/> answers what follows.</summary>
    private static async Task<(KernelBench Bench, CompactingModel Model, SessionActor Session)> OverflowingAsync(params Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] after)
    {
        var overflowing = new CompactingModel((_, _) => Summary("Read the files."), [.. Reads("big.txt", "a.txt", "b.txt", "c.txt", "d.txt"), .. after]);
        KernelBench bench = await BenchAsync(overflowing);

        // A window of 60,000 tokens: the conversation stays under its target, and the first read is old enough to summarise, the
        // four after it (3,800 tokens each) being the 15,000 tokens a compaction keeps.
        bench.Options = bench.Options with { Context = new Ag1.Kernel.Context.Compiler.CompilerOptions(WindowTokens: 60_000) };
        // Below the threshold at which a read is shaped as it arrives (context pass 2B), so that it is sent whole and is there to summarise.
        bench.Tools.Files["big.txt"] = new string('B', 24_000) + "\n";
        foreach (string name in new[] { "a.txt", "b.txt", "c.txt", "d.txt" })
        {
            bench.Tools.Files[name] = new string(name[0], 11_400) + "\n";
        }

        return (bench, overflowing, await bench.StartSessionAsync());
    }

    [Fact]
    public async Task A_context_overflow_is_journaled_compacts_and_sends_the_same_request_again_once_compiled_from_the_summary()
    {
        (KernelBench bench, CompactingModel overflowing, SessionActor session) = await OverflowingAsync(_ => [new Error(ErrorClass.Capacity, "AG1-PRV-099")], _ => ModelScript.Say("Done."));
        await using (bench)
        {
            Ag1.Kernel.Turns.TurnResult turn = await session.PromptAsync("Read the files.", Ct);

            // Nothing was over its target, so only the overflow compacted (AC-4.28); the request it refused was compiled again under
            // its own number and answered in the same turn (audit 2026-12-02, V5).
            IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
            Assert.True((turn.Outcome, turn.FinalText) == (Contracts.Events.TurnOutcome.EndTurn, "Done."), $"the turn ended {turn.Outcome}: {turn.Error?.Value} {turn.ErrorMessage}");
            Assert.Single(overflowing.Summaries);
            CompactionActivated activated = Assert.Single(events.OfType<CompactionActivated>());
            TurnRetryScheduled overflow = Assert.Single(events.OfType<TurnRetryScheduled>());
            Assert.Equal((ErrorClass.Capacity, "AG1-PRV-099", 2, 0L), (overflow.Class, overflow.Code, overflow.Attempt, (long)overflow.DelayMs));
            Assert.Equal([1, 2, 3, 4, 5, 6, 6], events.OfType<ContextCompiled>().Select(static compiled => compiled.Request));
            Assert.Equal(6, events.OfType<TurnModelResponded>().Last().Request);
            Assert.Contains($"[Messages 1-{activated.CutSeq} of this conversation, but for the user's current message, which follows this summary as it was written, are summarised below.", ((UserMessage)overflowing.Requests[^1].Messages[0]).Text, StringComparison.Ordinal);
            Assert.Equal("Read the files.", ((UserMessage)overflowing.Requests[^1].Messages[1]).Text);

            // Every request it sent, the refused one too, is put together again from the journal.
            IReadOnlyList<Ag1.Kernel.Context.Recorded.ReplayedRequest> replayed = await Ag1.Kernel.Context.Recorded.ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, session.SessionId, Ct);
            Assert.Equal(overflowing.Requests.Count, replayed.Count);
            Assert.All(Enumerable.Range(0, replayed.Count), at => Assert.Empty(RequestBytes.Differences(overflowing.Requests[at], replayed[at].Request!)));
        }
    }

    [Fact]
    public async Task A_second_overflow_in_the_turn_ends_it_with_the_providers_code_and_nothing_is_sent_a_third_time()
    {
        (KernelBench bench, CompactingModel overflowing, SessionActor session) = await OverflowingAsync(_ => [new Error(ErrorClass.Capacity, "AG1-PRV-099")], _ => [new Error(ErrorClass.Capacity, "AG1-PRV-099")], _ => ModelScript.Say("Never."));
        await using (bench)
        {
            Ag1.Kernel.Turns.TurnResult turn = await session.PromptAsync("Read the files.", Ct);

            Assert.Equal((Contracts.Events.TurnOutcome.Failed, "AG1-PRV-099"), (turn.Outcome, turn.Error?.Value));
            Assert.Equal(7, overflowing.Requests.Count);
            Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TurnRetryScheduled>());
        }
    }

    [Fact]
    public async Task Submit_summary_in_a_turn_is_refused_and_asks_nobody()
    {
        var model = new CompactingModel((_, _) => Summary("Never."), _ => Call("submit_summary", """{"objective":"Now.","currentState":"Now.","nextSteps":[],"failedApproaches":[],"decisions":[],"openItems":[],"fileRefs":[],"evidenceRefs":[]}"""), _ => ModelScript.Say("Refused."));
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Summarise.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OpProposed refused = Assert.Single(events.OfType<OpProposed>(), static proposed => string.Equals(proposed.Kind, "submit_summary.refused", StringComparison.Ordinal));

        // Not offered in a turn (row D-P8-102), so it is refused as a tool this session is not shown, with why and what to do instead.
        Assert.Equal(ErrorCodes.ToolUnknown.Value, Assert.Single(events.OfType<OpFailed>(), failed => failed.OperationId == refused.OperationId).ErrorCode);
        Assert.Contains("submit_summary is used only when the harness asks for a summary", model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content, StringComparison.Ordinal);
        Assert.Empty(events.OfType<CompactionReserved>());
        Assert.Empty(model.Summaries);
        Assert.Empty(bench.Presenter.Shown);
    }
}
