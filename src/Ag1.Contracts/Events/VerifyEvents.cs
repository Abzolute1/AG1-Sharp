using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

// Journal schema 6 (design spec P4.4 contracts 8 and 11; plan revision 35, design notes D10 and
// D11): verification receipts, and the reservations of a goal's budget.

/// <summary>What a verifier does.</summary>
public enum VerifierKind
{
    /// <summary>Never a kind; the value of an unset field.</summary>
    None = 0,

    /// <summary>It builds.</summary>
    Build,

    /// <summary>It tests.</summary>
    Test,

    /// <summary>
    /// It shows that the tests notice changes of the sources they test (journal schema 15, 2026-12-10): only a rigorous goal pins it, and
    /// its receipts carry their <see cref="StrengthResults"/>.
    /// </summary>
    Strength,

    /// <summary>
    /// It is an independent review of the goal's work by a reviewer in a session of its own (journal schema 15, 2026-12-10): only a rigorous
    /// goal pins it, and its receipts carry their <see cref="ReviewResults"/>.
    /// </summary>
    Review,
}

/// <summary>What a verifier run showed (contract 8).</summary>
public enum VerificationStatus
{
    /// <summary>Never a status; the value of an unset field.</summary>
    None = 0,

    /// <summary>Exit 0, not timed out, the whole output retained, and the "no tests" pattern did not match.</summary>
    Passed,

    /// <summary>A non-zero exit.</summary>
    Failed,

    /// <summary>The "no tests" pattern matched.</summary>
    NoTests,

    /// <summary>The time limit ended it.</summary>
    TimedOut,

    /// <summary>The output was not fully retained.</summary>
    Inconclusive,
}

/// <summary>What a reservation of the budget is for.</summary>
public enum BudgetClass
{
    /// <summary>Never a class; the value of an unset field.</summary>
    None = 0,

    /// <summary>Ordinary work, which may not touch the verification reserve.</summary>
    Normal,

    /// <summary>A verification-class tool, which may.</summary>
    Verification,
}

/// <summary>What a reservation pays for.</summary>
public enum BudgetKind
{
    /// <summary>Never a kind; the value of an unset field.</summary>
    None = 0,

    /// <summary>One model request and its tokens.</summary>
    ModelRequest,

    /// <summary>One tool call.</summary>
    ToolCall,
}

/// <summary><c>verify.recorded</c>: a <c>VerificationReceipt</c>, in the batch that settles the <c>check</c> operation.</summary>
/// <param name="ReceiptId">The receipt.</param>
/// <param name="OperationId">The <c>check</c> operation.</param>
/// <param name="VerifierId">The verifier.</param>
/// <param name="Kind">Whether it built or tested.</param>
/// <param name="VerifierConfigDigest">The verifier configuration it ran under.</param>
/// <param name="ArgvDigest">The digest of the argument vector it ran with.</param>
/// <param name="ExitCode">The exit code.</param>
/// <param name="Status">What the run showed.</param>
/// <param name="SourceRevisionBefore">The <c>content</c> source revision before the run.</param>
/// <param name="SourceRevisionAfter">The same after the run.</param>
/// <param name="OutputArtifact">The run's output.</param>
/// <param name="Baseline">Whether it ran before the goal's first operation that can change the workspace.</param>
/// <param name="ReleasedLeases">The leases the receipt cites, released in the same batch.</param>
/// <param name="GoalId">The goal it ran under, when there is one.</param>
/// <param name="Results">
/// Its certified results: only for a failed test run whose whole output proved them (plan revision 60,
/// design notes B2); absent otherwise, and in every receipt an earlier build wrote.
/// </param>
/// <param name="Strength">
/// What a strength check measured (journal schema 15): how many of its changes the tests caught, and each one they did not notice. Present
/// on every receipt of kind <see cref="VerifierKind.Strength"/> and on no other; absent in every receipt an earlier build wrote.
/// </param>
/// <param name="Review">
/// What an independent review came to (journal schema 15): its standing findings, its verified checked entries and why it failed. Present on
/// every receipt of kind <see cref="VerifierKind.Review"/> and on no other.
/// </param>
public sealed record VerificationRecorded(
    VerificationId ReceiptId,
    OperationId OperationId,
    string VerifierId,
    VerifierKind Kind,
    Sha256Digest VerifierConfigDigest,
    Sha256Digest ArgvDigest,
    int ExitCode,
    VerificationStatus Status,
    Sha256Digest SourceRevisionBefore,
    Sha256Digest SourceRevisionAfter,
    ArtifactId OutputArtifact,
    bool Baseline,
    IReadOnlyList<ArtifactId> ReleasedLeases,
    GoalId? GoalId = null,
    TestResults? Results = null,
    StrengthResults? Strength = null,
    ReviewResults? Review = null) : EventPayload
{
    /// <summary>Value equality, including the released leases one by one.</summary>
    public bool Equals(VerificationRecorded? other) =>
        other is not null
        && ReceiptId == other.ReceiptId
        && OperationId == other.OperationId
        && string.Equals(VerifierId, other.VerifierId, StringComparison.Ordinal)
        && Kind == other.Kind
        && VerifierConfigDigest == other.VerifierConfigDigest
        && ArgvDigest == other.ArgvDigest
        && ExitCode == other.ExitCode
        && Status == other.Status
        && SourceRevisionBefore == other.SourceRevisionBefore
        && SourceRevisionAfter == other.SourceRevisionAfter
        && OutputArtifact == other.OutputArtifact
        && Baseline == other.Baseline
        && Same.Items(ReleasedLeases, other.ReleasedLeases)
        && GoalId == other.GoalId
        && Equals(Results, other.Results)
        && Equals(Strength, other.Strength)
        && Equals(Review, other.Review);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(ReceiptId, OperationId, Status);
}

/// <summary>
/// <c>budget.reserved</c>: a model request or a tool call reserves its part of the goal's budget before it is
/// dispatched. A model request carries the three parts of its reservation.
/// </summary>
/// <param name="ReservationId">The reservation.</param>
/// <param name="GoalId">The goal.</param>
/// <param name="Class">Ordinary or verification work.</param>
/// <param name="Kind">A model request or a tool call.</param>
/// <param name="Tokens">The tokens reserved; 0 for a tool call.</param>
/// <param name="OperationId">The operation of a tool call.</param>
/// <param name="TurnId">The turn of a model request.</param>
/// <param name="EstimatedInput">For a model request, the estimated input tokens.</param>
/// <param name="MaximumOutput">For a model request, the most output tokens it may produce.</param>
/// <param name="Margin">For a model request, the uncertainty margin, 2,048.</param>
public sealed record BudgetReserved(
    ReservationId ReservationId,
    GoalId GoalId,
    BudgetClass Class,
    BudgetKind Kind,
    long Tokens,
    OperationId? OperationId = null,
    TurnId? TurnId = null,
    long? EstimatedInput = null,
    long? MaximumOutput = null,
    long? Margin = null) : EventPayload;

/// <summary><c>budget.settled</c>: the provider reported the usage; it is recorded as it is, never cut down.</summary>
/// <param name="ReservationId">The reservation.</param>
/// <param name="Tokens">The tokens used.</param>
public sealed record BudgetSettled(ReservationId ReservationId, long Tokens) : EventPayload;

/// <summary><c>budget.unresolved</c>: a dispatched request never reported its usage; it is charged in full.</summary>
/// <param name="ReservationId">The reservation.</param>
public sealed record BudgetUnresolved(ReservationId ReservationId) : EventPayload;

/// <summary><c>budget.reviewed</c>: the user reviewed unresolved reservations; they stay charged in full.</summary>
/// <param name="ReservationIds">The reservations.</param>
public sealed record BudgetReviewed(IReadOnlyList<ReservationId> ReservationIds) : EventPayload
{
    /// <summary>Value equality, including the reservations one by one.</summary>
    public bool Equals(BudgetReviewed? other) => other is not null && Same.Items(ReservationIds, other.ReservationIds);

    /// <inheritdoc />
    public override int GetHashCode() => ReservationIds.Count;
}
