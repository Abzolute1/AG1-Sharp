using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Context;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Subagents;

/// <summary>
/// One run of a child (design spec P4.4 contract 14; plan revision 52, design notes
/// T1 to T12), inside its parent's started <c>task</c> operation: spawned on the parent's stream and created on its
/// own, given its profile's tools and tier, started from the task's prompt and the parent's references, supervised
/// by a tap on its journal (the parent's checkpoints, the budget of the parent's goal, repetitions), and ended with an
/// artifact of its own and a summary on the parent's stream.
/// </summary>
internal sealed class ChildRun
{
    /// <summary>The longest summary of a result kept on the parent's stream.</summary>
    public const int SummaryUnits = 1_000;

    /// <summary>
    /// The most of a child's answer the parent's result shows inline, in UTF-16 units, about 8 KB (audit 2026-12-02 G6); the whole
    /// answer is an artifact of the parent's session, which its <c>artifact</c> tool reads.
    /// </summary>
    public const int InlineUnits = 8_000;

    private readonly ExecutionScope _parent;
    private readonly OperationRecord _operation;
    private readonly ChildOrder? _order;

    public ChildRun(ExecutionScope parent, OperationRecord operation, ChildOrder? order = null)
    {
        _parent = parent;
        _operation = operation;
        _order = order;
    }

    private KernelPorts Ports => _parent.Ports;

    /// <summary>Runs the child the call asks for and returns the parent's result; a child that ends without one is a failed call.</summary>
    public async Task<KernelPlan> PlanAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        TaskCall call = TaskCall.Read(arguments);
        if (call.ResumeFrom is { } resumed && _parent.Record.Subagents.Find(resumed) is { } earlier)
        {
            return await ResumeAsync(call, earlier, cancellationToken).ConfigureAwait(false);
        }

        SubagentId id = SubagentIds.Of(_operation.Id);
        SessionId childSession = SessionId.New(Ports.Ids);
        // No limit of time or tokens, and a turn limit only when the parent gave one (row D-P8-124); a goal's budget still pays for every request.
        var limits = Contracts.Events.SubagentLimits.Of(call.Turns);
        // Its claims are journaled with its spawn (parallel subagents of 2026-12-03); claiming the whole workspace records none.
        ChildClaims claims = call.Profile == SubagentProfile.Implement ? call.Writes : ChildClaims.Whole;
        var spawned = new SubagentSpawned(id, _operation.Id, call.Profile, childSession, limits, claims.IsWhole ? null : claims.Paths, _order?.Role, _order?.Item);
        await _parent.Journal.AppendAsync(spawned).ConfigureAwait(false);

        var record = new SessionRecord(childSession) { InheritedMode = _parent.Mode };
        var journal = new SessionJournal(Ports.Journal, Ports.Reader, Ports.Ids, record);

        // A child of a tainted parent is tainted from its creation, in its batch: what it is told may come from outside (audit 2026-12-02 K3).
        await journal.AppendAsync([new SessionCreated(_parent.Record.WorkspaceId, _parent.Record.PolicyRevision, ParentSessionId: _parent.Record.SessionId, SubagentId: id), .. ChildTaint.Inherited(_parent.Record, record)]).ConfigureAwait(false);

        var supervisor = new ChildSupervisor(_parent, journal, id, run: 1, limits, _parent.Options.MaxOutputTokens);
        journal.Tap = supervisor;
        await _parent.Journal.AppendAsync(new SubagentRunning(id, 1)).ConfigureAwait(false);
        TurnResult turn = await RunTurnAsync(id, call, spawned, journal, supervisor, Prompts.First(call, _parent.Record, checker: Checks(spawned)), rebuild: false, cancellationToken).ConfigureAwait(false);
        return await EndAsync(id, journal, supervisor, turn, call.Turns, limits, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether the child checks finished work: a checker of an Ultra turn, as its order or its spawn says.</summary>
    private bool Checks(SubagentSpawned spawned) => _order?.Checker ?? string.Equals(spawned.Role, SubagentRoles.Verify, StringComparison.Ordinal);

    /// <summary>
    /// A new run of a child that recovery suspended (T10): its session resumed as every session is, its interrupted
    /// operations never run again, its history rebuilt from its journal, and its checkpoints given as historical.
    /// </summary>
    private async Task<KernelPlan> ResumeAsync(TaskCall call, SubagentsRecord.Child earlier, CancellationToken cancellationToken)
    {
        SubagentId id = earlier.Spawned.SubagentId;
        SessionRecord record = await SessionJournal.LoadAsync(Ports.Reader, earlier.Spawned.ChildSessionId, CancellationToken.None).ConfigureAwait(false);
        record.InheritedMode = _parent.Mode;
        var journal = new SessionJournal(Ports.Journal, Ports.Reader, Ports.Ids, record);
        // A parent tainted since the child last ran taints it before it runs again, with its resumption when it was suspended (K3).
        EventPayload[] resuming = [.. record.State == SessionState.Suspended ? [new SessionResumed()] : Array.Empty<EventPayload>(), .. ChildTaint.Inherited(_parent.Record, record)];
        if (resuming.Length > 0)
        {
            await journal.AppendAsync(resuming).ConfigureAwait(false);
        }

        int run = earlier.Run + 1;
        // A resumed run has what is left of the child's turns (R5), and no cap when it had none (row D-P8-124).
        SubagentLimits limits = earlier.Spawned.Limits;
        TaskCall resumed = call with { Profile = earlier.Spawned.Profile, Turns = limits.LimitsTurns ? Math.Max(1, limits.Turns - earlier.Turns) : null };
        var supervisor = new ChildSupervisor(_parent, journal, id, run, earlier.Spawned.Limits, _parent.Options.MaxOutputTokens, earlier.Turns);
        journal.Tap = supervisor;
        await _parent.Journal.AppendAsync(new SubagentRunning(id, run)).ConfigureAwait(false);
        // A resumed child keeps the claims and the part it was spawned with.
        resumed = resumed with { Claims = earlier.Spawned.Claims };
        TurnResult turn = await RunTurnAsync(id, resumed, earlier.Spawned, journal, supervisor, Prompts.First(resumed, _parent.Record, earlier.Checkpoints, Checks(earlier.Spawned)), rebuild: true, cancellationToken).ConfigureAwait(false);
        return await EndAsync(id, journal, supervisor, turn, resumed.Turns, limits, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TurnResult> RunTurnAsync(SubagentId id, TaskCall call, SubagentSpawned spawned, SessionJournal journal, ChildSupervisor supervisor, string prompt, bool rebuild, CancellationToken cancellationToken)
    {
        KernelPorts ports = Ports with { Catalog = ChildCatalog.For(Ports.Catalog, call.Profile, call.Profile == SubagentProfile.Implement ? call.Writes : ChildClaims.Whole, Checks(spawned)) };
        if (TurnTaking.Current is not null)
        {
            // In a parallel step the child takes its turn with the baton at every request it sends (parallel subagents of 2026-12-03).
            ports = ports with { Model = new TakingTurnsModel(ports.Model), ToolHost = new TakingTurnsToolHost(ports.ToolHost) };
        }
        KernelOptions options = _parent.Options with
        {
            MaxRequestsPerTurn = call.Turns,
            MaxTier = call.Profile == SubagentProfile.Explore ? ContainmentTier.ReadOnly : _parent.Options.MaxTier,

            // A child spawns no child, is never an orchestration of its own, and is given no skill (skills of 2026-12-10).
            Agents = 1,
            Ultra = false,
            Skills = null,

            // A child's question is its parent's to answer, never the owner's: no replies are offered for it (2026-12-10).
            OffersDecisions = false,
        };
        var assembler = new ContextAssembler(journal.Record, ports.Catalog, ports.Ids, options, cold: rebuild);
        var results = new ToolResultResolver(journal.Record, ports.Catalog, ports.Blobs);
        if (rebuild)
        {
            // The child's own history, as a session that is opened again rebuilds it.
            await HistoryBuilder.RebuildAsync(journal.Record, assembler, results, ports, options.Renderer, CancellationToken.None).ConfigureAwait(false);
        }

        // The child decides under the parent's watch: a policy that tightens while it runs counts for its calls at once (audit 2026-12-02 K4).
        var runner = new TurnRunner(journal, ports, options, _parent.Presenter, assembler, results, observer: null, _parent.Watch);
        // The child stops with its parent's turn, and at its own wall clock (T6) only when its spawn gave it one: since row D-P8-124 none
        // does, and a child of an older journal keeps the five minutes it was spawned with.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using ITimer? clock = spawned.Limits.LimitsTime
            ? Ports.Time.CreateTimer(static state => ((CancellationTokenSource)state!).Cancel(), stop, TimeSpan.FromMilliseconds(spawned.Limits.WallClockMs), Timeout.InfiniteTimeSpan)
            : null;
        supervisor.Stop = stop;

        // The owner may stop this child at once from the session panel (C34); its stop is known while it runs.
        Ports.Children.Register(id, stop);
        try
        {
            return await runner.RunAsync(prompt, stop.Token).ConfigureAwait(false);
        }
        finally
        {
            Ports.Children.Unregister(id);
        }
    }

    /// <summary>
    /// The child's end: <paramref name="cap"/> is the most requests this run could make, null for none; <paramref name="limits"/> are those
    /// it was spawned with, which say what a failure can be put down to.
    /// </summary>
    private async Task<KernelPlan> EndAsync(SubagentId id, SessionJournal journal, ChildSupervisor supervisor, TurnResult turn, int? cap, SubagentLimits limits, CancellationToken parent)
    {
        if (Ports.Children.StoppedFor(id) is { } stopReason)
        {
            // Stopped by the owner (C34), or by its parallel step once enough others succeeded: it ends as cancelled, said so, and the
            // parent turn goes on with the call's failure.
            return new KernelPlan(Ending(new SubagentCancelled(id), id, journal), Result(id, journal.Record.SessionId, "cancelled", stopReason))
            {
                Failure = new ToolException(ErrorCodes.SubagentFailed, $"The child {TypedId.Format(id)} ended without a result: {stopReason}."),
            };
        }

        if (supervisor.Failure is { } stopped || turn.Outcome != TurnOutcome.EndTurn || turn.FinalText.Length == 0)
        {
            string reason = supervisor.Failure
                ?? (cap is { } most && turn.Requests >= most ? string.Create(CultureInfo.InvariantCulture, $"it reached its limit of {limits.Turns} turns")
                : turn.Outcome == TurnOutcome.Cancelled ? (parent.IsCancellationRequested ? "its parent's turn was cancelled" : limits.LimitsTime ? "it ran out of its time" : "it was stopped")
                : turn.Error?.Value ?? "it ended without an answer");
            return new KernelPlan(Ending(new SubagentFailed(id, Clip(reason)), id, journal), Result(id, journal.Record.SessionId, "failed", reason))
            {
                Failure = new ToolException(ErrorCodes.SubagentFailed, $"The child {TypedId.Format(id)} ended without a result: {reason}."),
            };
        }

        // The answer is recorded by a harness operation of the child, whose output it is (T9): an artifact of the
        // child's own session, as the journal requires of a child's result.
        OperationRecord recorded = await RecordAnswerAsync(journal, turn).ConfigureAwait(false);
        BlobReference stored = await ReceiptStore.StoreAsync(Ports.Blobs, Encoding.UTF8.GetBytes(turn.FinalText)).ConfigureAwait(false);
        ArtifactId artifact = ArtifactId.New(Ports.Ids);
        await journal.AppendAsync(new ArtifactRecorded(artifact, ArtifactKind.Output, stored.Digest, stored.Size, "task", recorded.Id, Selector: "result")).ConfigureAwait(false);
        string summary = Clip(turn.FinalText);

        // The whole answer is the parent's too: an output of its task operation, recorded after the outcome, in the batch that also
        // records the child's completion (audit 2026-12-02 G6). The child's own artifact stays the result the journal binds.
        ArtifactId shared = ArtifactId.New(Ports.Ids);
        string inline = Cut(turn.FinalText, InlineUnits);
        return new KernelPlan(Ending(new SubagentCompleted(id, artifact, summary), id, journal), Result(id, journal.Record.SessionId, "completed", inline, shared, turn.FinalText.Length - inline.Length))
        {
            AfterOutcome = [new ArtifactRecorded(shared, ArtifactKind.Output, stored.Digest, stored.Size, KernelTools.Task, _operation.Id, Selector: "result")],
        };
    }

    /// <summary>
    /// The child's end on the parent's stream, in the batch of the <c>task</c> operation's outcome: what it ended as, and the taint of
    /// a tainted child, whose answer may carry what it read from outside (audit 2026-12-02 K3).
    /// </summary>
    private EventPayload[] Ending(EventPayload end, SubagentId id, SessionJournal child) => [end, .. ChildTaint.Returned(child.Record, _parent.Record, id, _operation.Id)];

    /// <summary>What the journal calls the operation that records a child's answer (T9).</summary>
    public const string ResultKind = "task.result";

    private async Task<OperationRecord> RecordAnswerAsync(SessionJournal journal, TurnResult turn)
    {
        Contracts.Tools.ToolCatalogEntry entry = Ports.Catalog.Entries.First(static candidate => string.Equals(candidate.Name, KernelTools.SubmitSummary, StringComparison.Ordinal));
        var scope = new ExecutionScope(journal, Ports, _parent.Options, _parent.Presenter, _parent.Policy, _parent.Environment, turn.TurnId, _parent.Watch);
        JsonElement arguments = CognitionJson.Build(writer => writer.WriteString("answer", turn.FinalText));
        var request = new OperationRequest(
            ResultKind,
            entry,
            "task-result",
            Encoding.UTF8.GetBytes(arguments.GetRawText()),
            ToolEffect.StateOnly,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            entry.TimeoutMsDefault,
            new Dictionary<string, string>(StringComparer.Ordinal),
            Target: null,
            Describe: static () => []);
        OperationRecord recorded = await new OperationExecutor(scope).RunAsync(request, CancellationToken.None).ConfigureAwait(false);
        return recorded.State == OperationState.Succeeded
            ? recorded
            : throw new ToolException(ErrorCodes.SubagentFailed, $"The child's answer could not be recorded ({recorded.State}, {recorded.Reason}).");
    }

    private static string Clip(string text) => Cut(text, SummaryUnits);

    /// <summary>At most <paramref name="units"/> of <paramref name="text"/>, never half of a surrogate pair.</summary>
    private static string Cut(string text, int units) =>
        text.Length <= units ? text : text[..(char.IsHighSurrogate(text[units - 1]) ? units - 1 : units)];

    private static JsonElement Result(SubagentId id, SessionId child, string outcome, string summary, ArtifactId? artifact = null, int more = 0) => CognitionJson.Build(writer =>
    {
        writer.WriteString("subagent", TypedId.Format(id));
        writer.WriteString("session", child.ToString());
        writer.WriteString("outcome", outcome);
        writer.WriteString("summary", summary);
        if (artifact is { } found)
        {
            writer.WriteString("artifact", TypedId.Format(found));
        }

        if (more > 0)
        {
            writer.WriteNumber("more", more);
        }
    });
}
