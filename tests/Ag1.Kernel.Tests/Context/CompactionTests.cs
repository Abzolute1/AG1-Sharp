using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Summarising compaction, rung R7 (design spec P4.4 contract 13; plan revision 48,
/// design notes): when R1 to R6 leave the request over its target, the model is asked
/// for a summary of the conversation up to the cut; an accepted one is recorded, reserved and activated, and from
/// then on one summary marker stands for the summarised messages, after a restart too.
/// </summary>
public sealed class CompactionTests
{
    /// <summary>
    /// The window: one whose working target is twice the request's fixed head and 1,000 tokens more, the smallest a profile may
    /// have (audit 2026-12-02, V4). Derived from the head, so that a tool or a sentence added to it leaves the test as it is.
    /// </summary>
    internal static readonly int Window = WindowOf(goal: false);

    /// <summary>The window of a plain session, or with <paramref name="goal"/> of one that runs a goal and is shown its tools.</summary>
    internal static int WindowOf(bool goal) => (int)Math.Ceiling(((2 * HeadTokens(goal)) + 1_000) / 0.62m);

    // Each read stays just under a quarter of the working target, so that it is not stubbed when it arrives (V4), and three of
    // them with the fixed head are above the target, so that R1 to R6 cannot bring the request under it.
    private static int FileChars(int window) => (ContextBudget.From(new CompilerOptions(window), 4_096).ResultCap - 200) * 3;

    /// <summary>
    /// The estimated tokens of a request's fixed head under the default catalog: a third of its UTF-16 units. The preview tool, offered
    /// only while the desktop shows previews (plan revision 167), is not counted: these sizes were set before it, and no session here has it.
    /// Nor are the tools the session is not shown (row D-P8-102): those of a goal in a plain session, and in either submit_plan and
    /// submit_summary, so that the head is the one the requests carry, as before those tools were held back.
    /// </summary>
    private static int HeadTokens(bool goal)
    {
        string[] hidden = [.. OfferedCatalog.PreviewTools, Kernel.Execution.KernelTools.SubmitPlan, Kernel.Execution.KernelTools.SubmitSummary, .. goal ? [] : ShownTools.GoalTools.Concat(ShownTools.ExecutionTools)];
        byte[] tools = ModelCodec.EncodeTools([.. Ag1.Tools.Catalog.ToolCatalog.CreateDefault().Entries.Where(entry => !hidden.Contains(entry.Name, StringComparer.Ordinal)).Select(static entry => entry.ToDefinition())]);
        return (Kernel.Context.SystemPrompt.Text.Length + System.Text.Encoding.UTF8.GetCharCount(tools) + 2) / 3;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static IReadOnlyList<ModelEvent> Summary(string objective, string? openItems = null) =>
        Call("submit_summary", "{\"objective\":\"" + objective + "\",\"currentState\":\"Reading the files.\",\"nextSteps\":[],\"failedApproaches\":[],\"decisions\":[\"Read the files one by one.\"],\"openItems\":[" + (openItems ?? string.Empty) + "],\"fileRefs\":[\"a.txt\"],\"evidenceRefs\":[]}");

    internal static async Task<KernelBench> BenchAsync(Domain.Ports.IModelProvider<ModelRequest, ModelEvent> model, bool goal = false)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        // An output limit of 8,192 leaves the three protected reads above the trigger of R7, W − output − margin (audit 2026-12-02, X7):
        // over its target and under the trigger a request is sent as it is, and only one that does not fit is summarised. With the
        // limit of 4,096 these tests had, the request is over its target, fits, and is rightly not summarised any more.
        int window = WindowOf(goal);
        bench.Options = bench.Options with { Context = new CompilerOptions(WindowTokens: window), MaxOutputTokens = 8_192 };
        foreach (string name in new[] { "a.txt", "b.txt", "c.txt", "d.txt" })
        {
            bench.Tools.Files[name] = new string(name[0], FileChars(window)) + "\n";
        }

        await bench.SetModeAsync(Domain.Policy.SessionMode.Autonomous);
        return bench;
    }

    internal static Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] Reads(params string[] files) =>
        [.. files.Select(static file => (Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>)(_ => Call("read", "{\"path\":\"" + file + "\"}")))];

    [Fact]
    public async Task An_over_target_request_is_compacted_and_the_summary_stands_for_the_earlier_messages()
    {
        var model = new CompactingModel((_, _) => Summary("Read the four files."), [.. Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await BenchAsync(model);
        var profile = Domain.Providers.ProviderProfile.LocalDefault with { Id = "summarising" };
        bench.Options = bench.Options with { Provider = profile };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        CompactionActivated[] activations = [.. events.OfType<CompactionActivated>()];
        Assert.NotEmpty(activations);
        Assert.Equal(activations.Length, model.Summaries.Count);

        // A summary request goes to the session's own profile, as every request does (plan revision 61, C1).
        Assert.All(model.SummaryProfiles, summary => Assert.Same(profile, summary));
        Assert.True(activations.Zip(activations.Skip(1)).All(static pair => pair.First.CutSeq < pair.Second.CutSeq), "each later compaction cuts later");
        foreach (CompactionActivated activated in activations)
        {
            CompactionReserved reserved = events.OfType<CompactionReserved>().Single(one => one.CompactionId == activated.CompactionId);
            ArtifactRecorded summary = events.OfType<ArtifactRecorded>().Single(artifact => artifact.ArtifactId == activated.SummaryRef);
            OpProposed recorded = events.OfType<OpProposed>().Single(proposed => proposed.OperationId == summary.OperationId);
            Assert.Equal(("compaction.summary", ArtifactKind.Output, "summary", "submit_summary"), (recorded.Kind, summary.Kind, summary.Selector, summary.Tool));
            Assert.Equal(activated.CutSeq + 1, activated.KeptFromSeq);

            // The reservation is the last event of its batch, right after the artifact, and the activation comes next.
            int at = Index(events, payload => ReferenceEquals(payload, reserved));
            Assert.Same(summary, events[at - 1]);
            Assert.Same(activated, events[at + 1]);
        }

        // Each summary request saw the conversation up to its cut, then the instruction.
        Assert.All(model.Summaries, static asked => Assert.Contains("Call submit_summary once", ((UserMessage)asked.Messages[^1]).Text, StringComparison.Ordinal));

        // The last request: one summary marker where the first message stood, the messages after the cut as they were.
        ModelRequest after = model.Requests[^1];
        string marker = ((UserMessage)after.Messages[0]).Text;
        Assert.Contains($"[Messages 1-{activations[^1].CutSeq} of this conversation, but for the user's current message, which follows this summary as it was written, are summarised below.", marker, StringComparison.Ordinal);
        Assert.Contains("the model's own account", marker, StringComparison.Ordinal);
        Assert.Contains("objective: Read the four files.", marker, StringComparison.Ordinal);
        // Changed in this pass (audit 2026-12-02, V7): this asserted that the user's message of the turn was summarised with the rest,
        // the defect. What the user asked for now is never summarised: it stands as written, right after the summary marker.
        Assert.Equal("Read the files.", ((UserMessage)after.Messages[1]).Text);
        Assert.All(activations, static activated => Assert.Equal(1, activated.PinnedSeq));

        // A summarised message is the summary marker's alone: no custody marker names it (C1).
        Assert.DoesNotContain(after.Messages.OfType<UserMessage>(), static message => message.Text.Contains("Earlier parts of this conversation were archived", StringComparison.Ordinal));
        Assert.Contains(events.OfType<ContextCompiled>().Last().Parts!.Markers, static record => record.Kind == MarkerKind.Summary);
    }

    [Fact]
    public async Task Under_a_goal_the_summary_request_is_reserved_and_settled_in_batches_of_its_own()
    {
        // The summary names every id the instruction asks for: here the goal's.
        var model = new CompactingModel(
            (request, _) => Summary("Read the files.", string.Join(',', System.Text.RegularExpressions.Regex.Matches(((UserMessage)request.Messages[^1]).Text, "[a-z]{3}_[0-9a-f]{32}", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)).Select(static match => "\"" + match.Value + "\""))),
            [.. Reads("a.txt", "b.txt", "c.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await BenchAsync(model, goal: true);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new Ag1.Kernel.Goals.GoalSpec("Read the files", [], GoalMode.Direct), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.NotEmpty(events.OfType<CompactionActivated>());
        BudgetReserved[] requests = [.. events.OfType<BudgetReserved>().Where(static reserved => reserved.Kind == BudgetKind.ModelRequest)];
        Assert.Equal(events.OfType<TurnModelRequested>().Count() + model.Summaries.Count, requests.Length);

        // A summary request's reservation stands alone in its batch, not before a turn request; it is settled with what it used.
        BudgetReserved[] summaries = [.. requests.Where(reserved => events[Index(events, payload => ReferenceEquals(payload, reserved)) + 1] is not TurnModelRequested)];
        Assert.Equal(model.Summaries.Count, summaries.Length);
        Assert.All(summaries, summary => Assert.Contains(events.OfType<BudgetSettled>(), settled => settled.ReservationId == summary.ReservationId));
    }

    [Fact]
    public async Task A_leased_result_is_never_summarised_and_the_cut_stays_before_its_call()
    {
        var model = new CompactingModel(
            (_, _) => Summary("Read the four files."),
            [_ => Call("read", """{"path":"a.txt"}"""), _ => Call("artifact", """{"op":"list"}"""), requests => Call("artifact", "{\"op\":\"lease\",\"id\":\"" + ReactiveModel.Ids(requests[^1], "art")[0] + "\"}"), .. Reads("b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await BenchAsync(model);

        // The leased read fits the lease budget, a tenth of the target, or the lease is refused (audit 2026-12-02, V10).
        bench.Tools.Files["a.txt"] = new string('a', (ContextBudget.From(new CompilerOptions(Window), 4_096).LeaseBudget - 300) * 3) + "\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        // The first read is leased, so nothing before it but the user's message could be summarised: too little to ask for (R6, C8).
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<LeaseGranted>());
        Assert.Empty(model.Summaries);
        Assert.Empty(events.OfType<CompactionReserved>());
    }
}
