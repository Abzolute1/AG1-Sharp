using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The repetition guard before a model's call of a goal at work (P4.4 contract 12; plan revision 47,
/// design notes B12 to B15, R8 to R11): the call's target is read by the tool host, and a
/// call the session has seen twice with the same result within the window is refused rather than run a third time.
/// </summary>
internal sealed class RepetitionGuard
{
    /// <summary>The harness's own operation that reads a target's identity; it reserves nothing (R7, R10).</summary>
    public const string IdentityKind = "guard.identity";

    /// <summary>
    /// How much sooner than the journal the Kernel lets an observation age out: the block is appended a moment after it
    /// is decided, so the journal, counting from later, always counts at least what the Kernel counted.
    /// </summary>
    private static readonly TimeSpan Margin = TimeSpan.FromSeconds(1);

    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;

    public RepetitionGuard(ExecutionScope scope, OperationExecutor executor)
    {
        _scope = scope;
        _executor = executor;
    }

    /// <summary>
    /// The key the call is watched under, or null when it is not watched (R8); <c>Refused</c> when the call was refused
    /// here, blocked as a repetition or with a target that could not be read.
    /// </summary>
    public async Task<(GuardKey? Key, bool Refused)> BeforeAsync(ToolCallBlock call, PreparedToolCall prepared, CancellationToken cancellationToken)
    {
        // The call as the catalog prepared it (2026-12-10): a path the catalog forgave (./src, src/, ws:/src, the root's
        // absolute path) is read here as the tool will run it, so one target has one key however the model spelled it,
        // and a path forgiven to the workspace root has no file target, as a call without a path has none.
        using JsonDocument arguments = JsonDocument.Parse(prepared.ArgsCanonical);
        if (_scope.Record.ActiveGoal is not { } goal || !BudgetLedger.AtWork(goal.Phase) || !BudgetBatches.IsModelCall(prepared.Entry.Name) || IsStatusRead(prepared.Entry.Name, arguments.RootElement))
        {
            return (null, false);
        }

        // A read of a skill (skills of 2026-12-10) names no file of the workspace: the Kernel serves it from the Host, and the tool host
        // cannot read the identity of skill:NAME, so taking it for a file's path refused the read the tail tells the model to make, in every
        // goal at work (trial of candidate 5bb57a4, 2026-12-11). It is watched as a call about the workspace is.
        string? path = string.Equals(prepared.Entry.Name, Skills.SkillReads.ReadTool, StringComparison.Ordinal) && Skills.SkillOrder.Of(arguments.RootElement) is not null
            ? null
            : TargetOf(arguments.RootElement);
        Sha256Digest? file = null;
        if (path is not null)
        {
            (bool read, file) = await IdentityAsync(call.Id, path, cancellationToken).ConfigureAwait(false);
            if (!read)
            {
                // A target the tool host could not read is never guessed: the call is not run (R10). The refusal is observed under the
                // call's tool and arguments and a target that names the unidentified path, so the same call refused the same way meets the
                // guard's ladder as any repeated call does (2026-12-11: a goal made the same refused call 22 times and nothing stopped it,
                // since the refusal came before the guard's count and its operation, read.refused, is not the call's kind).
                var unidentified = new GuardKey(prepared.Entry.Name, Sha256Digest.Compute(prepared.ArgsCanonical.Span), RevisionOf(Unidentified + path), IsFile: false);
                if (_scope.Record.Guard.SeenTwice(unidentified.Tool, unidentified.Args, unidentified.Target, _scope.Ports.Time.GetUtcNow() + Margin))
                {
                    await BlockAsync(goal, unidentified, prepared, call.Id, BlockedRefusal(prepared.Entry.Name, path), cancellationToken).ConfigureAwait(false);
                    return (null, true);
                }

                OperationRecord refused = await RefuseAsync(prepared, call.Id, new ToolException(ErrorCodes.PathIoFailed, $"The identity of '{path}' could not be read, so the call was not run. Check the path with ls, then make the call again."), cancellationToken).ConfigureAwait(false);
                if (refused.ResultDigest is { } answer)
                {
                    await _scope.Journal.AppendAsync(new GuardObserved(unidentified.Tool, unidentified.Args, answer, unidentified.Target)).ConfigureAwait(false);
                }

                return (null, true);
            }

        }

        // A call with no file target is about the workspace: any change to it lets the call run again (R12); and a call the harness
        // judges by its own record of the goal's checks, by what that record holds as well (2026-12-11).
        Sha256Digest target = file ?? Judged(prepared.Entry.Name, goal, await WorkspaceTargetAsync(goal, cancellationToken).ConfigureAwait(false));
        var key = new GuardKey(prepared.Entry.Name, Sha256Digest.Compute(prepared.ArgsCanonical.Span), target, IsFile: file is not null)
        {
            TestRun = TestRetry.Identity(prepared.Entry.Name, arguments.RootElement, goal.Id),
        };
        DateTimeOffset now = _scope.Ports.Time.GetUtcNow();
        if (key.TestRun is { } test && _scope.Record.Guard.SeenTwice(GuardObserved.TestFailure, test, target, now + Margin))
        {
            var repeat = new GuardKey(GuardObserved.TestFailure, test, target, IsFile: false);
            var why = new ToolException(ErrorCodes.RepetitionBlocked, "These tests already failed twice with the same status on this workspace revision. Changing the reporter or description does not justify another run. Inspect the earlier output, narrow the selection or fix the cause first. A second block can stall the goal.");
            await BlockAsync(goal, repeat, prepared, call.Id, why, cancellationToken).ConfigureAwait(false);
            return (null, true);
        }

        if (!_scope.Record.Guard.SeenTwice(key.Tool, key.Args, key.Target, now + Margin))
        {
            return (key, false);
        }

        await BlockAsync(goal, key, prepared, call.Id, Blocked(prepared.Entry.Name, path), cancellationToken).ConfigureAwait(false);
        return (null, true);
    }

    /// <summary>What the target of a call whose path the tool host could not identify is the revision of, followed by the path.</summary>
    private const string Unidentified = "unidentified:";

    /// <summary>
    /// Blocks <paramref name="key"/>'s call, seen twice with the same result: <c>guard.blocked</c>, and the goal's stall when this is its
    /// second live block; the model is told <paramref name="refusal"/>.
    /// </summary>
    private async Task BlockAsync(Sessions.GoalRecord goal, GuardKey key, PreparedToolCall prepared, string callId, ToolException refusal, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _scope.Ports.Time.GetUtcNow();

        // The second live block of a goal stalls it, in the block's own batch (D7): a block that was cleared or aged out
        // of the guard's window since does not count (audit G11). Counted at now, before the journal stamps the block,
        // the Kernel counts at least what the journal counts, so it never leaves out a stall the journal owes.
        bool stalls = goal.GuardBlocks + 1 >= 2 && _scope.Record.Guard.LiveBlocks(now) + 1 >= 2 && BudgetLedger.CanStall(goal.Phase);
        EventPayload[] block = stalls
            ? [new GuardBlocked(key.Tool, key.Args, key.Target), new GoalStalled(goal.Id, StallReason.Repetition)]
            : [new GuardBlocked(key.Tool, key.Args, key.Target)];
        await _scope.Journal.AppendAsync(block).ConfigureAwait(false);
        await RefuseAsync(prepared, callId, refusal, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether a call only reads the state of the session's own work (audit of 2026-12-02, G11): a job's status or tail,
    /// the task state, the todo list, the artifacts listed. Polling a quiet job returns the same result by design, so
    /// such a call is never a repetition to block.
    /// </summary>
    public static bool IsStatusRead(string tool, JsonElement arguments)
    {
        string? action = arguments.ValueKind == JsonValueKind.Object
            && (arguments.TryGetProperty("action", out JsonElement named) || arguments.TryGetProperty("op", out named))
            && named.ValueKind == JsonValueKind.String ? named.GetString() : null;
        return (tool, action) is ("job", "status" or "tail") or ("task_state", "get") or ("todo", "list") or ("artifact", "list");
    }

    /// <summary>
    /// The workspace's <c>stat</c> revision, the target of a call without a file: read once for the calls of one model
    /// request (G11), and again after an operation of the goal that can change the workspace has started or a check has
    /// run, and at every call while a background job runs, which can change it at any time.
    /// </summary>
    private async Task<Sha256Digest> WorkspaceTargetAsync(Sessions.GoalRecord goal, CancellationToken cancellationToken)
    {
        SessionRecord record = _scope.Record;
        string? key = record.Jobs.Live > 0 || record.OpenTurn is not { } turn
            ? null
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{turn.Id}/{turn.RequestsSent}/{goal.Changes}/{record.Receipts.Count}");
        if (key is not null && record.Guard.WorkspaceTarget(key) is { } known)
        {
            return known;
        }

        Sha256Digest revision = await StallTriple.SourceAsync(record, _scope.Ports.ToolHost, cancellationToken).ConfigureAwait(false);
        if (key is not null)
        {
            record.Guard.RememberWorkspaceTarget(key, revision);
        }

        return revision;
    }

    /// <summary>
    /// The target of a call of <paramref name="tool"/> about the workspace at <paramref name="workspace"/> (2026-12-11): for <c>todo</c>
    /// and <c>complete</c>, whose answers the harness gives by the goal's step checks, its plan's version and the verifiers' receipts,
    /// the workspace together with how many of each the record holds; for any other tool, the workspace alone. A check that ran and
    /// passed changes no file, and the guard blocked a <c>todo</c> call that closed the step it had just checked, refused twice before
    /// the check ran, as a call whose result would not change, and stalled the goal (the trial of candidate fe09a90). The same call
    /// with nothing new recorded between is still a repetition; the check itself is watched as any command is.
    /// </summary>
    private Sha256Digest Judged(string tool, Sessions.GoalRecord goal, Sha256Digest workspace) => tool is "todo" or KernelTools.Complete
        ? RevisionOf(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{workspace}|step checks {goal.Plan.Checks}|plan version {goal.Plan.Version}|receipts {_scope.Record.Receipts.Count}"))
        : workspace;

    /// <summary>A call's target: its <c>path</c> argument, when it has one (R9).</summary>
    public static string? TargetOf(JsonElement arguments) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("path", out JsonElement path) && path.ValueKind == JsonValueKind.String && path.GetString() is { Length: > 0 } named
            ? named
            : null;

    /// <summary>The revision of a file's <paramref name="identity"/>, as the tool host reported it (R10).</summary>
    public static Sha256Digest RevisionOf(string identity) => Sha256Digest.Compute(Encoding.UTF8.GetBytes(identity));

    private static ToolException Blocked(string tool, string? path) => new(
        ErrorCodes.RepetitionBlocked,
        $"This {tool} call{(path is null ? string.Empty : $" of '{path}'")} already ran twice with the same arguments, the same target and the same result in the last {GuardRecord.Freshness.TotalSeconds:0} s, so it was not run again. Its result will not change: take another approach. A second block stalls the goal.");

    private static ToolException BlockedRefusal(string tool, string path) => new(
        ErrorCodes.RepetitionBlocked,
        $"This {tool} call of '{path}' was already refused twice with the same arguments and the same answer in the last {GuardRecord.Freshness.TotalSeconds:0} s: the harness cannot identify that path, so the call is not run, and making it again will not change that. Take another approach: list the folder with ls to find the path you mean. A second block stalls the goal.");

    private Task<OperationRecord> RefuseAsync(PreparedToolCall prepared, string callId, ToolException refusal, CancellationToken cancellationToken) =>
        _executor.RunAsync(BudgetGate.Refused(prepared, callId, refusal), cancellationToken);

    /// <summary>
    /// The target file's revision, read by the tool host's <c>identity</c> in T1: <c>Read</c> false when that did not
    /// succeed, and <c>File</c> null when the path names no file.
    /// </summary>
    private async Task<(bool Read, Sha256Digest? File)> IdentityAsync(string callId, string path, CancellationToken cancellationToken)
    {
        var request = new OperationRequest(
            IdentityKind,
            KernelTools.IdentityEntry,
            callId,
            Arguments(path),
            ToolEffect.Read,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            KernelTools.IdentityEntry.TimeoutMsDefault,
            new Dictionary<string, string>(StringComparer.Ordinal),
            Target: null,
            Describe: static () => []);
        OperationRecord read = await _executor.RunAsync(request, cancellationToken).ConfigureAwait(false);
        if (read is not { State: OperationState.Succeeded, ResultDigest: { } digest })
        {
            return (false, null);
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(_scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        return !receipt.Data.TryGetProperty("identity", out JsonElement identity) ? (false, null)
            : identity.ValueKind == JsonValueKind.String ? (true, RevisionOf(identity.GetString()!))
            : identity.ValueKind == JsonValueKind.Null ? (true, null)
            : (false, null);
    }

    private static byte[] Arguments(string path)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("path", path);
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }
}
