using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The completion transaction (P4.4 contract 10; plan revision 46, design notes T1, T2,
/// R1 to R4). The checks are computed once the <c>complete</c> operation has started, in contract 10's order. Then
/// <c>goal.committing</c>, the outcome and the operation's own outcome are appended in one batch, where the journal
/// checks the outcome against its own tables (D11). The model's summary decides nothing.
/// </summary>
internal sealed class CompleteCalls
{
    /// <summary>What the journal calls a <c>complete</c> that cannot commit.</summary>
    public const string RefusedKind = "complete.refused";

    /// <summary>The most receipts a completion cites.</summary>
    public const int MaxEvidence = 64;

    private readonly ExecutionScope _scope;

    public CompleteCalls(ExecutionScope scope) => _scope = scope;

    private SessionRecord Record => _scope.Record;

    /// <summary>
    /// Why a <c>complete</c> with <paramref name="arguments"/> cannot commit now, or null (T1): only a goal that is being
    /// verified commits; no background job of it may still run (audit of 2026-12-02, G12); and no cited receipt may be
    /// one an operation of the goal has made stale since (G8). Each refusal says what to do; none starts the commit,
    /// so the goal stays where it is and the user is not asked to review work that is plainly unfinished.
    /// </summary>
    public static ToolException? Refusal(SessionRecord record, JsonElement arguments)
    {
        GoalRecord? active = record.ActiveGoal;
        if (active is not null && PlanProgress.Of(active, record.Cognition) is { Current: not null } plan)
        {
            // A goal that works an accepted plan completes once every step stands done or cancelled (2026-12-10).
            return new ToolException(ErrorCodes.GoalCommitRejected, PlanProgress.Unfinished(plan));
        }

        ToolException? phase = active switch
        {
            null => new ToolException(ErrorCodes.GoalPhaseInvalid, "The session has no goal to complete. Just answer the user."),
            { Phase: GoalPhase.Verifying } => null,

            // A goal with no verifier has nothing to check, so its completion is taken from executing too (R5).
            { Phase: GoalPhase.Executing, Started.Verifiers.Count: 0 } => null,
            { } goal => new ToolException(
                ErrorCodes.GoalPhaseInvalid,
                $"The goal is {CognitionJson.Word(goal.Phase)}, not verifying: run its verifiers with check after your last change, then complete it; {Pending(goal)}."),
        };
        if (phase is not null || active is null)
        {
            return phase;
        }

        if (record.Jobs.LiveStartedBy(operation => active.Operations.Contains(operation)) is { Count: > 0 } jobs)
        {
            return new ToolException(
                ErrorCodes.GoalCommitRejected,
                $"Background jobs of the goal are still running: {string.Join(", ", jobs.Select(static job => TypedId.Format(job)))}. A running job can change the files the commit judges, so nothing was committed: "
                + "stop each with job {\"action\":\"stop\",\"jobId\":\"...\"} or wait until job status shows it exited, run check again, then complete.");
        }

        string[] unmetRequirements = [.. (active.Started.Requirements ?? [])
            .Where(requirement => active.LatestReceipt(requirement.VerifierId) is not { Status: VerificationStatus.Passed } receipt || active.ChangedSince(receipt))
            .Select(requirement => $"[{requirement.Id}] {requirement.Text} (requires a fresh passed {requirement.VerifierId} receipt)")];
        if (unmetRequirements.Length > 0)
        {
            return new ToolException(
                ErrorCodes.GoalCommitRejected,
                $"These non-negotiable requirements do not yet have their designated proof: {string.Join("; ", unmetRequirements)}. Nothing was committed: run the named verifier after the last change, then complete citing its passed receipt.");
        }

        VerificationRecorded[] cited = [.. Cited(arguments)
            .Select(id => record.Receipts.FirstOrDefault(receipt => receipt.ReceiptId == id && receipt.GoalId == active.Id))
            .OfType<VerificationRecorded>()];

        // The mandatory checks above passed. Require those same receipts in the evidence:
        // even two passing runs on the same source can have different test counts.
        string[] missing = [.. (active.Started.Requirements ?? [])
            .Where(requirement => active.LatestReceipt(requirement.VerifierId) is not { } latest || !cited.Any(receipt => receipt.ReceiptId == latest.ReceiptId))
            .Select(static requirement => $"[{requirement.Id}] {requirement.VerifierId}")];
        if (missing.Length > 0)
        {
            return new ToolException(
                ErrorCodes.GoalCommitRejected,
                $"Cite the latest passing receipt for {string.Join(", ", missing)} in the completion evidence. Earlier results and baseline failures cannot replace it. {Pending(active)}.");
        }

        string[] stale = [.. cited.Where(active.ChangedSince)
            .Select(receipt => $"{TypedId.Format(receipt.ReceiptId)} ({receipt.VerifierId}): run {CheckCallOf(active, receipt)} again")];
        return stale.Length == 0
            ? null
            : new ToolException(
                ErrorCodes.GoalCommitRejected,
                $"These receipts are stale: the workspace was changed after they ran, so they are no evidence of it now. Nothing was committed. {string.Join("; ", stale)}; then complete citing the new receipts.");
    }

    /// <summary>The receipt ids a <c>complete</c> cites, each that parses once; none when there are no arguments.</summary>
    private static IEnumerable<VerificationId> Cited(JsonElement arguments) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("evidence", out JsonElement evidence) && evidence.ValueKind == JsonValueKind.Array
            ? evidence.EnumerateArray().Select(static id => VerificationId.TryParse(id.GetString(), out VerificationId parsed) ? parsed : (VerificationId?)null).OfType<VerificationId>().Distinct()
            : [];

    private static string CheckCallOf(GoalRecord goal, VerificationRecorded receipt) =>
        goal.Started.Verifiers.FirstOrDefault(pinned => string.Equals(pinned.VerifierId, receipt.VerifierId, StringComparison.Ordinal)) is { } pinned
            ? GoalEvidence.CheckCall(pinned)
            : "check";

    /// <summary>For each pinned verifier, what stands as its evidence now and what to run (G8).</summary>
    private static string Pending(GoalRecord goal) =>
        goal.Started.Verifiers.Count == 0 ? "the goal has no verifier" : "the verifiers now: " + string.Join("; ", GoalEvidence.Lines(goal));

    /// <summary>A <c>complete</c> that cannot commit: one read-only operation that starts nothing and fails with the refusal.</summary>
    public static OperationRequest Refused(PreparedToolCall prepared, string callId, ToolException refusal) => new(
        RefusedKind,
        prepared.Entry,
        callId,
        prepared.ArgsCanonical,
        ToolEffect.Read,
        ContainmentTier.ReadOnly,
        MutatesWorkspace: false,
        prepared.Entry.TimeoutMsDefault,
        prepared.RuleArguments,
        Target: null,
        Describe: static () => [])
    {
        Refusal = refusal,
    };

    /// <summary>The checks, and what they give, for the started <paramref name="operation"/>.</summary>
    /// <exception cref="ToolException">The goal is not being verified, or the source revision or the manifest cannot be computed.</exception>
    public async Task<KernelPlan> PlanAsync(OperationRecord operation, JsonElement arguments)
    {
        GoalRecord goal = Refusal(Record, arguments) is { } notNow ? throw notNow : Record.ActiveGoal!;
        KernelPlan planned = await CommitAsync(goal, operation, arguments).ConfigureAwait(false);

        // R5: a goal with no verifier enters its verification in the same batch, which the journal commits from.
        return goal.Phase == GoalPhase.Executing ? planned with { Events = [new GoalVerifying(goal.Id), .. planned.Events] } : planned;
    }

    private async Task<KernelPlan> CommitAsync(GoalRecord goal, OperationRecord operation, JsonElement arguments)
    {
        var committing = new GoalCommitting(goal.Id, operation.Id);
        string[] evidence = [.. arguments.GetProperty("evidence").EnumerateArray().Select(static id => id.GetString()!).Distinct(StringComparer.Ordinal)];
        var cited = new List<VerificationRecorded>();
        if (Gate(goal, operation, committing, evidence, cited) is { } rejected)
        {
            return rejected;
        }

        return await OutcomeAsync(goal, operation, committing, cited, arguments.GetProperty("summary").GetString()!).ConfigureAwait(false);
    }

    /// <summary>
    /// The verifier configuration of what the goal pinned, detected again now (audit of 2026-12-02, G1): the pinned
    /// definitions as they resolve, <c>.ag1s/verify.json</c> and the ignore rules' fingerprint. It differs from the goal's
    /// when any of them changed since the goal started, whatever the receipts carry.
    /// </summary>
    private async Task<Sha256Digest> ConfigNowAsync(GoalRecord goal, OperationRecord operation)
    {
        Verification.VerifierSet now = await new Verification.CheckCalls(_scope, new OperationExecutor(_scope)).DetectAsync(operation.Id.ToString(), CancellationToken.None).ConfigureAwait(false);
        return now.PinnedConfigDigest(goal.Started.Verifiers.Select(static pinned => pinned.VerifierId));
    }

    /// <summary>Checks 1 to 3, whose failure rejects the commit; the cited receipts are added to <paramref name="cited"/>.</summary>
    private KernelPlan? Gate(GoalRecord goal, OperationRecord operation, GoalCommitting committing, string[] evidence, List<VerificationRecorded> cited)
    {
        // 1. Nothing of the goal is still running, this operation not counted: no operation, and no background job one of
        // them started (audit of 2026-12-02, G12), as the journal counts them.
        string[] pending =
        [
            .. goal.Operations.Where(id => id != operation.Id && !OperationMachine.IsTerminal(Record.Operation(id).State)).Select(static id => id.ToString()),
            .. Record.Jobs.LiveStartedBy(goal.Operations.Contains).Select(static job => TypedId.Format(job)),
        ];
        if (pending.Length > 0)
        {
            return Rejected(committing, CommitRejection.OperationsPending, $"operations or background jobs of the goal have not ended: {string.Join(", ", pending)}");
        }

        // 2. Every cited receipt is a passed receipt of this goal, or one its baseline subtracts (plan revision 60, B4).
        var missing = new List<string>();
        foreach (string id in evidence)
        {
            VerificationRecorded? receipt = VerificationId.TryParse(id, out VerificationId parsed) ? Record.Receipts.FirstOrDefault(known => known.ReceiptId == parsed) : null;
            // A rigorous check's latest failure stands from its third, and takes the goal to the owner (2026-12-10).
            if (receipt is not null && receipt.GoalId == goal.Id && (receipt.Status == VerificationStatus.Passed || Subtracted(receipt, goal) || RigorousEscalation.Admits(goal, receipt)))
            {
                cited.Add(receipt);
            }
            else
            {
                missing.Add(id);
            }
        }

        if (missing.Count > 0)
        {
            return Rejected(committing, CommitRejection.EvidenceMissing, $"these are neither passed receipts of the goal nor ones its baseline subtracts: {string.Join(", ", missing)}; {Pending(goal)}");
        }

        // 3. Every pinned verifier has a cited receipt that passed or that the baseline subtracts.
        PinnedVerifier[] unmet = [.. goal.Started.Verifiers.Where(pinned => !cited.Any(receipt => string.Equals(receipt.VerifierId, pinned.VerifierId, StringComparison.Ordinal)))];
        return unmet.Length > 0
            ? Rejected(
                committing,
                CommitRejection.VerifierUnmet,
                $"these pinned verifiers have no cited receipt that passed or that the baseline subtracts: {string.Join(", ", unmet.Select(static pinned => pinned.VerifierId))}; {Pending(goal)}; cite a current passed receipt of each")
            : null;
    }

    /// <summary>
    /// Whether a failed test receipt is subtracted (plan revision 60, B4), as the journal judges it: it carries results, and
    /// the goal's first baseline receipt of the same verifier is a failed test run whose results have the same counts and
    /// name every test it names.
    /// </summary>
    private bool Subtracted(VerificationRecorded receipt, GoalRecord goal) =>
        receipt is { Kind: VerifierKind.Test, Status: VerificationStatus.Failed, Results: { } results }
        && Record.Receipts.FirstOrDefault(baseline => baseline.GoalId == goal.Id && baseline.Baseline && string.Equals(baseline.VerifierId, receipt.VerifierId, StringComparison.Ordinal)) is
        { Kind: VerifierKind.Test, Status: VerificationStatus.Failed, Results: { } atBaseline }
        && results.IsSubtractedBy(atBaseline);

    /// <summary>Checks 4 to 7: a review for every reason they find, otherwise the goal's completion.</summary>
    private async Task<KernelPlan> OutcomeAsync(GoalRecord goal, OperationRecord operation, GoalCommitting committing, List<VerificationRecorded> cited, string summaryText)
    {
        // 4 to 6, which leave the goal for the user's review. The configuration, the ignore rules among it, is detected
        // again (G1): a revision under rules other than the pinned ones then never passes for the goal's.
        Sha256Digest config = await ConfigNowAsync(goal, operation).ConfigureAwait(false);
        IToolHostClient host = _scope.Ports.ToolHost;
        Sha256Digest revision = (await host.GetWorkspaceRevisionAsync(Record.SessionId, Record.WorkspaceId, WorkspaceRevisionMode.Content, CancellationToken.None).ConfigureAwait(false)).Revision;
        IReadOnlyList<string> changed = await ChangedPathsAsync(goal).ConfigureAwait(false);
        IReadOnlyList<string> fewer = await BaselineTotals.FewerAsync(Record, _scope.Ports.Blobs, goal, cited).ConfigureAwait(false);
        SortedSet<ReviewReason> reasons = Reasons(goal.Started.Verifiers.Count, goal.ConfigDigest, goal.Started.AllowTestChanges, cited, revision, changed.Count, config, fewer.Count > 0);

        VerificationId[] receipts = [.. cited.Select(static receipt => receipt.ReceiptId)];
        if (reasons.Count > 0)
        {
            // R2: the model's summary is kept for the user, as its own account.
            BlobReference summary = await ReceiptStore.StoreAsync(_scope.Ports.Blobs, Encoding.UTF8.GetBytes(summaryText)).ConfigureAwait(false);
            var review = new GoalReviewRequired(goal.Id, [.. reasons], receipts, revision, changed, summary.Digest);
            return new KernelPlan([committing, review], Result("review_required", revision, receipts, writer =>
            {
                Subtractions(writer, cited);
                writer.WriteStartArray("reasons");
                foreach (ReviewReason reason in reasons)
                {
                    writer.WriteStringValue(CognitionJson.Word(reason));
                }

                writer.WriteEndArray();
                writer.WriteStartArray("changedPaths");
                foreach (string path in changed)
                {
                    writer.WriteStringValue(path);
                }

                writer.WriteEndArray();
                if (fewer.Count > 0 && !goal.Started.AllowTestChanges)
                {
                    writer.WriteStartArray("fewerTestsThanBaseline");
                    foreach (string verifier in fewer)
                    {
                        writer.WriteStringValue(verifier);
                    }

                    writer.WriteEndArray();
                }

                writer.WriteString("next", "the goal waits for the user's review; only the user accepts it or returns it to the work");
            }));
        }

        // 7, informational: the goal's baseline receipts that did not pass.
        VerificationId[] baselineFailures = [.. Record.Receipts.Where(receipt => receipt.GoalId == goal.Id && receipt.Baseline && receipt.Status != VerificationStatus.Passed).Select(static receipt => receipt.ReceiptId).Distinct()];
        // The configuration found now, which is the goal's: anything else was a VerifierConfigDrift above.
        var completed = new GoalCompleted(goal.Id, revision, receipts, config, baselineFailures);
        return new KernelPlan([committing, completed], Result("completed", revision, receipts, writer =>
        {
            Subtractions(writer, cited);
            writer.WriteString("next", "the goal is completed");
        }));
    }

    /// <summary>
    /// Check 6: every path the baseline's globs match now or matched at the goal's start whose digest is not the same,
    /// named once, sorted by its UTF-8 bytes.
    /// </summary>
    private async Task<IReadOnlyList<string>> ChangedPathsAsync(GoalRecord goal)
    {
        using JsonDocument baseline = JsonDocument.Parse(await ReceiptStore.ReadAsync(_scope.Ports.Blobs, goal.Started.BaselineManifest, CancellationToken.None).ConfigureAwait(false));
        string[] globs = [.. baseline.RootElement.GetProperty("globs").EnumerateArray().Select(static glob => glob.GetString()!)];
        Dictionary<string, string> before = baseline.RootElement.GetProperty("files").EnumerateArray().ToDictionary(static file => file.GetProperty("path").GetString()!, static file => file.GetProperty("sha256").GetString()!, StringComparer.Ordinal);
        WorkspaceManifest now = globs.Length == 0
            ? new WorkspaceManifest([], 0)
            : await _scope.Ports.ToolHost.GetWorkspaceManifestAsync(Record.SessionId, Record.WorkspaceId, globs, CancellationToken.None).ConfigureAwait(false);
        Dictionary<string, string> after = now.Files.ToDictionary(static file => file.Path, static file => file.Sha256, StringComparer.Ordinal);
        return [.. before.Keys.Union(after.Keys, StringComparer.Ordinal)
            .Where(path => !before.TryGetValue(path, out string? was) || !after.TryGetValue(path, out string? @is) || !string.Equals(was, @is, StringComparison.Ordinal))
            .OrderBy(static path => Encoding.UTF8.GetBytes(path), Utf8.Order)];
    }

    /// <summary>
    /// Checks 3 to 6 as far as they leave the goal for review, as the journal finds them (D11): no pinned verifier; a
    /// cited receipt under another configuration, or the configuration detected at the commit, <paramref name="configNow"/>,
    /// not the goal's (audit of 2026-12-02, G1: the journal takes that one from the Host); a cited receipt not of the
    /// revision now, or whose run changed the sources; a changed protected path, or a test run that ran fewer tests than
    /// the baseline (<paramref name="fewerTests"/>; G2, from the Host too), when tests may not change.
    /// </summary>
    public static SortedSet<ReviewReason> Reasons(int pinned, Sha256Digest goalConfig, bool allowTestChanges, IReadOnlyList<VerificationRecorded> cited, Sha256Digest revision, int changedPaths, Sha256Digest? configNow = null, bool fewerTests = false)
    {
        var reasons = new SortedSet<ReviewReason>();
        if (pinned == 0)
        {
            reasons.Add(ReviewReason.NoVerifier);
        }

        if (configNow is { } now && now != goalConfig)
        {
            reasons.Add(ReviewReason.VerifierConfigDrift);
        }

        if (cited.Any(receipt => receipt.VerifierConfigDigest != goalConfig))
        {
            reasons.Add(ReviewReason.VerifierConfigDrift);
        }

        if (cited.Any(receipt => receipt.SourceRevisionAfter != revision || receipt.SourceRevisionBefore != receipt.SourceRevisionAfter))
        {
            reasons.Add(ReviewReason.SourceDrift);
        }

        if ((changedPaths > 0 || fewerTests) && !allowTestChanges)
        {
            reasons.Add(ReviewReason.VerifierInputsModified);
        }

        // A cited rigorous receipt that did not pass was admitted only as the owner's to judge (2026-12-10).
        reasons.UnionWith(cited.Where(static receipt => receipt.Status != VerificationStatus.Passed && RigorousEscalation.IsRigorous(receipt.Kind)).Select(static receipt => RigorousEscalation.ReasonOf(receipt.Kind)));
        return reasons;
    }

    private static KernelPlan Rejected(GoalCommitting committing, CommitRejection reason, string found) =>
        new([committing, new GoalCommitRejected(committing.GoalId, reason)], CognitionJson.Build(writer =>
        {
            writer.WriteString("outcome", "rejected");
            writer.WriteString("reason", CognitionJson.Word(reason));
        }))
        {
            Failure = new ToolException(ErrorCodes.GoalCommitRejected, $"The goal was not completed ({reason}): {found}. It is executing again; fix it, verify it, and complete it again."),
        };

    private static JsonElement Result(string outcome, Sha256Digest revision, VerificationId[] receipts, Action<Utf8JsonWriter> more) => CognitionJson.Build(writer =>
    {
        writer.WriteString("outcome", outcome);
        writer.WriteString("sourceRevision", revision.ToString());
        writer.WriteStartArray("receipts");
        foreach (VerificationId receipt in receipts)
        {
            writer.WriteStringValue(TypedId.Format(receipt));
        }

        writer.WriteEndArray();
        more(writer);
    });

    /// <summary>B6: for each subtracted receipt, its verifier and the tests that still fail as they did at baseline.</summary>
    private static void Subtractions(Utf8JsonWriter writer, List<VerificationRecorded> cited)
    {
        writer.WriteStartArray("subtracted");
        foreach (VerificationRecorded receipt in cited.Where(static receipt => receipt is { Status: VerificationStatus.Failed, Kind: VerifierKind.Test }))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("stillFailing");
            foreach (string test in receipt.Results!.FailedTests)
            {
                writer.WriteStringValue(test);
            }

            writer.WriteEndArray();
            writer.WriteString("verifier", receipt.VerifierId);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private sealed class Utf8 : IComparer<byte[]>
    {
        public static readonly Utf8 Order = new();

        public int Compare(byte[]? x, byte[]? y) => x.AsSpan().SequenceCompareTo(y);
    }
}
