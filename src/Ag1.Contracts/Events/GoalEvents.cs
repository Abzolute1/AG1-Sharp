using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

// Journal schema 6 (design spec P4.4 contracts 1, 10 and 16, §7.3.5 goal phase; plan revision 35,
// design notes D1): one event for each transition of a goal's phase machine, on its session's stream.

/// <summary>How a goal begins.</summary>
public enum GoalMode
{
    /// <summary>Never a mode; the value of an unset field.</summary>
    None = 0,

    /// <summary>The goal is executed at once.</summary>
    Direct,

    /// <summary>The goal is planned first, read-only, and executed once the user accepts a plan.</summary>
    PlanFirst,
}

/// <summary>Why the completion transaction left a goal for the user to review (contract 10, checks 3 to 6).</summary>
public enum ReviewReason
{
    /// <summary>Never a reason; the value of an unset field.</summary>
    None = 0,

    /// <summary>No verifier profile is active, so nothing could verify the goal.</summary>
    NoVerifier,

    /// <summary>A cited receipt was made under another verifier configuration than the goal's.</summary>
    VerifierConfigDrift,

    /// <summary>The sources changed after a cited receipt, or a verifier changed them.</summary>
    SourceDrift,

    /// <summary>A path that a verifier reads (a protected glob) was added, removed or changed.</summary>
    VerifierInputsModified,

    /// <summary>
    /// A rigorous goal's independent review failed three times since the goal started or the owner last returned it, and the model completed
    /// citing the latest failed review, still current (2026-12-10): the owner judges its findings.
    /// </summary>
    ReviewFindings,

    /// <summary>
    /// A rigorous goal's strength check failed three times since the goal started or the owner last returned it, and the model completed
    /// citing the latest failed one, still current (2026-12-10): the owner judges the changes its tests did not notice.
    /// </summary>
    TestStrengthBelowBar,
}

/// <summary>Why the completion transaction returned a goal to execution (contract 10, checks 1 to 3).</summary>
public enum CommitRejection
{
    /// <summary>Never a reason; the value of an unset field.</summary>
    None = 0,

    /// <summary>An operation of the goal had not ended.</summary>
    OperationsPending,

    /// <summary>A cited receipt does not exist, belongs to another goal or did not pass.</summary>
    EvidenceMissing,

    /// <summary>An active verifier has no passing receipt.</summary>
    VerifierUnmet,
}

/// <summary>Why a goal stopped making progress (contracts 11 and 12).</summary>
public enum StallReason
{
    /// <summary>Never a reason; the value of an unset field.</summary>
    None = 0,

    /// <summary>The same stall triple ended three turns in a row.</summary>
    NoProgress,

    /// <summary>The repetition guard blocked a call a second time.</summary>
    Repetition,

    /// <summary>A dimension of the budget reached its limit.</summary>
    BudgetExhausted,

    /// <summary>More than three dispatched requests never reported their usage.</summary>
    UsageUnresolved,
}

/// <summary>
/// The limits of a goal's budget (contract 11). Each limit is optional (the owner, 2026-12-05, row D-P8-115): a dimension at its type's
/// largest value, <see cref="NoLimit"/> or <see cref="NoLimitCount"/>, has no limit, which no spend can reach.
/// </summary>
/// <param name="Tokens">Model tokens, input and output together.</param>
/// <param name="WallClockMs">Wall-clock time from the goal's start, in milliseconds.</param>
/// <param name="ToolCalls">Tool calls.</param>
/// <param name="ModelRequests">Model requests.</param>
public sealed record GoalBudgets(long Tokens, long WallClockMs, int ToolCalls, int ModelRequests)
{
    /// <summary>The tokens or milliseconds of a dimension without a limit.</summary>
    public const long NoLimit = long.MaxValue;

    /// <summary>The tool calls or model requests of a dimension without a limit.</summary>
    public const int NoLimitCount = int.MaxValue;

    /// <summary>A budget with no limit on any dimension.</summary>
    public static GoalBudgets Unlimited { get; } = new(NoLimit, NoLimit, NoLimitCount, NoLimitCount);

    /// <summary>Whether the tokens are limited.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LimitsTokens => Tokens != NoLimit;

    /// <summary>Whether the time worked is limited.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LimitsTime => WallClockMs != NoLimit;

    /// <summary>Whether the tool calls are limited.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LimitsToolCalls => ToolCalls != NoLimitCount;

    /// <summary>Whether the model requests are limited.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LimitsRequests => ModelRequests != NoLimitCount;

    /// <summary>Whether any dimension is without a limit.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AnyUnlimited => !LimitsTokens || !LimitsTime || !LimitsToolCalls || !LimitsRequests;
}

/// <summary>A verifier that was active when the goal started, pinned by its definition digest (contract 8).</summary>
/// <param name="VerifierId">The verifier, as <c>&lt;profile&gt;.&lt;kind&gt;</c>.</param>
/// <param name="Profile">Its profile, such as <c>dotnet</c>.</param>
/// <param name="Kind">Whether it builds or tests.</param>
/// <param name="DefinitionDigest">SHA-256 of the canonical JSON of its definition.</param>
public sealed record PinnedVerifier(string VerifierId, string Profile, VerifierKind Kind, Sha256Digest DefinitionDigest);

/// <summary>
/// A non-negotiable part of a goal, with the pinned verifier that can prove it. A requirement is not satisfied by a
/// model summary, a baseline subtraction, or a verifier that passed before the latest workspace change: completion
/// requires a fresh passed receipt of <see cref="VerifierId"/>.
/// </summary>
/// <param name="Id">A stable, goal-local identifier chosen by the owner.</param>
/// <param name="Text">What must be true when the goal completes.</param>
/// <param name="VerifierId">The pinned verifier that proves this requirement.</param>
public sealed record GoalRequirement(string Id, string Text, string VerifierId);

/// <summary><c>goal.started</c>: a goal begins, from <c>Draft</c> to <c>Planning</c> or <c>Executing</c>.</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="Objective">What the goal is to achieve, as the user stated it.</param>
/// <param name="Criteria">The acceptance criteria, as the user stated them.</param>
/// <param name="Mode">Whether it is planned first.</param>
/// <param name="AllowTestChanges">Whether the goal may change what a verifier reads.</param>
/// <param name="Budgets">The limits of its budget.</param>
/// <param name="VerifierConfigDigest">The digest of the verifier configuration, pinned for the goal's life.</param>
/// <param name="Verifiers">The verifiers active at the start.</param>
/// <param name="BaselineManifest">The blob of path → digest for every protected-glob match at the start.</param>
/// <param name="SourceRevision">The <c>content</c> source revision at the start.</param>
/// <param name="Requirements">The non-negotiable requirements and their independent proof paths; null in older journals.</param>
/// <param name="Rigorous">
/// True for a goal started as rigorous (journal schema 15, 2026-12-10): it pins, besides what every goal pins, each active verifier's
/// strength check, so that it cannot complete until its tests were shown to notice changes of the code. Absent for any other goal, never
/// false, so that an ordinary goal's record is what it was before.
/// </param>
/// <param name="Specs">
/// The files the goal names as its specification, as they were at its start (journal schema 16): a plan is submitted only once every
/// line of each was read in the goal. Null in older journals and when the goal names none.
/// </param>
/// <param name="PlanByRule">
/// Whether a plan that passes the harness's checks is accepted by rule rather than asked of the owner (schema 16): the owner's choice
/// at the start, for a plan-first goal that runs unattended. Null, the owner answers, as in older journals.
/// </param>
public sealed record GoalStarted(
    GoalId GoalId,
    string Objective,
    IReadOnlyList<string> Criteria,
    GoalMode Mode,
    bool AllowTestChanges,
    GoalBudgets Budgets,
    Sha256Digest VerifierConfigDigest,
    IReadOnlyList<PinnedVerifier> Verifiers,
    Sha256Digest BaselineManifest,
    Sha256Digest SourceRevision,
    IReadOnlyList<GoalRequirement>? Requirements = null,
    bool? Rigorous = null,
    IReadOnlyList<GoalSpecFile>? Specs = null,
    bool? PlanByRule = null) : EventPayload
{
    /// <summary>Value equality, including the criteria and the verifiers one by one.</summary>
    public bool Equals(GoalStarted? other) =>
        other is not null
        && GoalId == other.GoalId
        && string.Equals(Objective, other.Objective, StringComparison.Ordinal)
        && Same.Items(Criteria, other.Criteria)
        && Mode == other.Mode
        && AllowTestChanges == other.AllowTestChanges
        && Budgets == other.Budgets
        && VerifierConfigDigest == other.VerifierConfigDigest
        && Same.Items(Verifiers, other.Verifiers)
        && BaselineManifest == other.BaselineManifest
        && SourceRevision == other.SourceRevision
        && Same.Items(Requirements ?? [], other.Requirements ?? [])
        && Rigorous == other.Rigorous
        && Same.Items(Specs ?? [], other.Specs ?? [])
        && (PlanByRule ?? false) == (other.PlanByRule ?? false);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(GoalId, Criteria.Count, Verifiers.Count, Requirements?.Count ?? 0);
}

/// <summary><c>goal.plan_submitted</c>: the model submitted a plan, from <c>Planning</c> to <c>PlanSubmitted</c>.</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="PlanId">The plan.</param>
/// <param name="OperationId">The <c>submit_plan</c> operation, whose approval is the user's answer.</param>
/// <param name="PlanDigest">The digest of the canonical plan, which is stored as a blob under it.</param>
public sealed record GoalPlanSubmitted(GoalId GoalId, PlanId PlanId, OperationId OperationId, Sha256Digest PlanDigest) : EventPayload;

/// <summary><c>plan.accepted</c>: the user accepted the plan, from <c>PlanSubmitted</c> to <c>Executing</c>.</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="PlanId">The plan.</param>
/// <param name="ByRule">
/// True when the plan was accepted by the rule the owner chose at the goal's start, having passed the harness's checks, and not by the
/// owner's answer (schema 16); null when the owner accepted it.
/// </param>
public sealed record PlanAccepted(GoalId GoalId, PlanId PlanId, bool? ByRule = null) : EventPayload;

/// <summary><c>plan.rejected</c>: the user rejected the plan, from <c>PlanSubmitted</c> back to <c>Planning</c>.</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="PlanId">The plan.</param>
/// <param name="Reason">What the user said, when anything.</param>
public sealed record PlanRejected(GoalId GoalId, PlanId PlanId, string? Reason = null) : EventPayload;

/// <summary><c>goal.verifying</c>: from <c>Executing</c> to <c>Verifying</c>.</summary>
/// <param name="GoalId">The goal.</param>
public sealed record GoalVerifying(GoalId GoalId) : EventPayload;

/// <summary><c>goal.executing</c>: from <c>Verifying</c> back to <c>Executing</c>.</summary>
/// <param name="GoalId">The goal.</param>
public sealed record GoalExecuting(GoalId GoalId) : EventPayload;

/// <summary><c>goal.committing</c>: the <c>complete</c> operation began the completion transaction, from <c>Verifying</c>.</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="OperationId">The <c>complete</c> operation.</param>
public sealed record GoalCommitting(GoalId GoalId, OperationId OperationId) : EventPayload;

/// <summary><c>goal.completed</c>: the completion transaction committed, from <c>Committing</c> to <c>Completed</c>.</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="SourceRevision">The <c>content</c> source revision recomputed inside the transaction.</param>
/// <param name="Receipts">The receipts cited as evidence.</param>
/// <param name="VerifierConfigDigest">The goal's pinned verifier configuration digest.</param>
/// <param name="BaselineFailures">Receipts of checks that failed at baseline and still fail, not counted against the goal.</param>
public sealed record GoalCompleted(
    GoalId GoalId,
    Sha256Digest SourceRevision,
    IReadOnlyList<VerificationId> Receipts,
    Sha256Digest VerifierConfigDigest,
    IReadOnlyList<VerificationId> BaselineFailures) : EventPayload
{
    /// <summary>Value equality, including the receipts one by one.</summary>
    public bool Equals(GoalCompleted? other) =>
        other is not null
        && GoalId == other.GoalId
        && SourceRevision == other.SourceRevision
        && Same.Items(Receipts, other.Receipts)
        && VerifierConfigDigest == other.VerifierConfigDigest
        && Same.Items(BaselineFailures, other.BaselineFailures);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(GoalId, SourceRevision, Receipts.Count);
}

/// <summary><c>goal.review_required</c>: the transaction found drift; only the user can accept or return the goal.</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="Reasons">What the checks found.</param>
/// <param name="Receipts">The receipts that were cited.</param>
/// <param name="SourceRevision">The source revision recomputed inside the transaction.</param>
/// <param name="ChangedPaths">The protected paths that were added, removed or changed.</param>
/// <param name="Summary">The blob of the model's own summary, shown labelled as the model's unverified account.</param>
public sealed record GoalReviewRequired(
    GoalId GoalId,
    IReadOnlyList<ReviewReason> Reasons,
    IReadOnlyList<VerificationId> Receipts,
    Sha256Digest SourceRevision,
    IReadOnlyList<string> ChangedPaths,
    Sha256Digest? Summary = null) : EventPayload
{
    /// <summary>Value equality, including the lists one by one.</summary>
    public bool Equals(GoalReviewRequired? other) =>
        other is not null
        && GoalId == other.GoalId
        && Same.Items(Reasons, other.Reasons)
        && Same.Items(Receipts, other.Receipts)
        && SourceRevision == other.SourceRevision
        && Same.Items(ChangedPaths, other.ChangedPaths)
        && Summary == other.Summary;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(GoalId, Reasons.Count, Receipts.Count, ChangedPaths.Count);
}

/// <summary><c>goal.commit_rejected</c>: the transaction refused, and the goal returns to <c>Executing</c>.</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="Reason">What was missing.</param>
public sealed record GoalCommitRejected(GoalId GoalId, CommitRejection Reason) : EventPayload;

/// <summary><c>goal.stalled</c>: the goal stopped making progress and waits for the user.</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="Reason">Why.</param>
/// <param name="Needed">
/// For <see cref="StallReason.BudgetExhausted"/> only: the tokens the goal's next model request had to reserve, when what is left of its
/// token limit could not pay for it (journal schema 13, row D-P8-115), so that it pauses at its limit instead of failing; absent otherwise.
/// </param>
public sealed record GoalStalled(GoalId GoalId, StallReason Reason, long? Needed = null) : EventPayload;

/// <summary><c>goal.resumed</c>: the user resumed a stalled or paused goal, which returns to <c>Executing</c>.</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="Budgets">
/// The goal's new limits, which hold from this event on, its spend kept (journal schema 13, row D-P8-115); absent when the limits stay
/// as they were, and in every older journal.
/// </param>
public sealed record GoalResumed(GoalId GoalId, GoalBudgets? Budgets = null) : EventPayload;

/// <summary>
/// <c>goal.paused</c> (journal schema 13, row D-P8-115): the owner paused an executing or verifying goal, which stops where it is and
/// waits for the owner as a stalled goal does, with no reason of a stall: nothing continues it until the owner resumes or cancels it.
/// </summary>
/// <param name="GoalId">The goal.</param>
public sealed record GoalPaused(GoalId GoalId) : EventPayload
{
    /// <summary>The harness could not admit the next automatic turn. Absent for an owner's pause.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ContinuationRefused { get; init; }
}

/// <summary><c>goal.review_accepted</c>: the user accepted a goal that required review; it is <c>Completed</c>.</summary>
/// <param name="GoalId">The goal.</param>
public sealed record GoalReviewAccepted(GoalId GoalId) : EventPayload;

/// <summary><c>goal.review_returned</c>: the user returned a goal that required review to <c>Executing</c>.</summary>
/// <param name="GoalId">The goal.</param>
public sealed record GoalReviewReturned(GoalId GoalId) : EventPayload;

/// <summary><c>goal.abandoned</c>: the goal ends without completion.</summary>
/// <param name="GoalId">The goal.</param>
/// <param name="Reason">Why, in words.</param>
public sealed record GoalAbandoned(GoalId GoalId, string Reason) : EventPayload;
