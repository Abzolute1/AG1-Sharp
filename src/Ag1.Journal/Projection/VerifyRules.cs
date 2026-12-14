using Ag1.Contracts.Events;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for <c>verify.recorded</c> (design spec P4.4 contract 8; plan revision 35,
/// design notes D11): a receipt is made in the batch that settles a <c>check</c> operation of
/// the session, after its outcome (plan revision 41, R5), names its output artifact, passes only with exit 0, is a
/// baseline only for a goal none of whose operations that can change the workspace has started and only when it ran on
/// the goal's starting revision (audit of 2026-12-02, G3), and releases, in the same event, the leases it cites.
/// </summary>
internal static class VerifyRules
{
    /// <summary>The tool whose operations make receipts.</summary>
    public const string CheckTool = "check";

    /// <summary>The longest verifier id.</summary>
    public const int MaxVerifierId = 128;

    public static void Record(VerificationRecorded recorded, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The receipts of");
        if (tables.Receipts.Find(recorded.ReceiptId) is not null)
        {
            throw Reject.AlreadyExists($"Receipt {recorded.ReceiptId}");
        }

        OperationRow operation = OperationRules.Load(recorded.OperationId, session, tables);
        bool settledHere = operation.State is OperationState.Succeeded or OperationState.Failed
            && (context.Replaying || context.Batch.SettledHere(operation.OperationId));
        if (!settledHere || !string.Equals(operation.Kind, CheckTool, StringComparison.Ordinal))
        {
            throw Reject.Precondition($"A receipt is made in the batch that settles a check operation, after its outcome; {operation.OperationId} is a {operation.Kind} operation, {operation.State}.");
        }

        RequireShape(recorded);
        if (tables.Artifacts.Find(recorded.OutputArtifact)?.SessionId != session.SessionId)
        {
            throw Reject.NotFound($"Output artifact {recorded.OutputArtifact} of session {session.SessionId}");
        }

        if (recorded.GoalId is { } goal && tables.Goals.Find(goal)?.SessionId != session.SessionId)
        {
            throw Reject.NotFound($"Goal {goal} of session {session.SessionId}");
        }

        if (recorded.Baseline && (recorded.GoalId is not { } baselineGoal || !IsBaseline(recorded, tables.Goals.Find(baselineGoal)!, context, tables)))
        {
            throw Reject.Precondition(
                "A baseline receipt belongs to a goal, is recorded before any operation of the goal that can change the workspace starts, and ran on the revision the goal started from.");
        }

        if (recorded.ReleasedLeases.Distinct().Count() != recorded.ReleasedLeases.Count)
        {
            throw Reject.InvalidPayload("A receipt names each lease it releases once.");
        }

        foreach (Domain.Ids.ArtifactId leased in recorded.ReleasedLeases)
        {
            LeaseRules.ReleaseByReceipt(leased, recorded.ReceiptId, session, context, tables);
        }

        tables.Receipts.Insert(new ReceiptRow(
            recorded.ReceiptId,
            session.SessionId,
            recorded.GoalId,
            recorded.OperationId,
            recorded.VerifierId,
            recorded.Kind,
            recorded.VerifierConfigDigest,
            recorded.ArgvDigest,
            recorded.ExitCode,
            recorded.Status,
            recorded.SourceRevisionBefore,
            recorded.SourceRevisionAfter,
            recorded.OutputArtifact,
            recorded.Baseline,
            context.Seq,
            recorded.Results,
            recorded.Strength,
            recorded.Review));
    }

    /// <summary>
    /// Whether a receipt may be a baseline of <paramref name="goal"/> (audit of 2026-12-02, G3): no operation of the goal
    /// that can change the workspace (<c>shell</c>, <c>job</c>, a subagent, an MCP call, not only <c>write</c> and
    /// <c>edit</c>) has started, and its run began on the revision the goal started from, so nothing changed it by any
    /// route. Events recorded under the earlier rule, a <c>write</c> or <c>edit</c> alone, are rebuilt under that rule.
    /// </summary>
    private static bool IsBaseline(VerificationRecorded recorded, GoalRow goal, in EventContext context, JournalTables tables) =>
        context.Replaying
            ? !tables.References.GoalWritten(goal.GoalId)
            : !tables.References.GoalMutated(goal.GoalId) && recorded.SourceRevisionBefore == goal.SourceRevision;

    private static void RequireShape(VerificationRecorded recorded)
    {
        // Plan revision 60, B2: results belong to a failed test run, and are well formed.
        if (recorded.Results is { } results
            && (recorded.Kind != VerifierKind.Test || recorded.Status != VerificationStatus.Failed || !results.IsWellFormed()))
        {
            throw Reject.InvalidPayload(
                $"A receipt's results are a failed test run's: 1 to {TestResults.MaxFailedTests} failing tests in ordinal order, each once and 1 to {TestResults.MaxNameLength} units, within the counts.");
        }

        if (recorded.Kind == VerifierKind.None || recorded.Status == VerificationStatus.None)
        {
            throw Reject.InvalidPayload("A receipt is of a build, a test, a strength check or a review, and has one of the five statuses.");
        }

        // Journal schema 15: a review's receipt, and only one, carries what the review came to; it passes exactly when that is a pass.
        if ((recorded.Kind == VerifierKind.Review) != (recorded.Review is not null)
            || (recorded.Review is { } review && (!review.IsWellFormed() || (recorded.Status == VerificationStatus.Passed) != review.Passes()
                || recorded.Status is not (VerificationStatus.Passed or VerificationStatus.Failed))))
        {
            throw Reject.InvalidPayload(
                $"A review's receipt, and no other, carries what the review came to: counts within their limits and a reason unless it passed; it passes exactly when no finding stands, at least {ReviewResults.FewestChecked} checked entries verified and a verdict was given, and it otherwise failed.");
        }

        // Journal schema 15: a strength check's receipt, and only one, carries what it measured; it passes only when that meets the bar.
        if ((recorded.Kind == VerifierKind.Strength) != (recorded.Strength is not null)
            || (recorded.Strength is { } strength && (!strength.IsWellFormed() || (recorded.Status == VerificationStatus.Passed && !strength.Meets()))))
        {
            throw Reject.InvalidPayload(
                $"A strength check's receipt, and no other, carries what it measured: at most {StrengthResults.MaxChanges} changes, as many survivors as were not caught, each with a path, a line and a changed line, in order; it passes only with at least nine in ten of at least {StrengthResults.MinChanges} changes caught, or of every site when there are fewer.");
        }

        if (recorded.VerifierId.Length is 0 or > MaxVerifierId
            || !recorded.VerifierId.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_'))
        {
            throw Reject.InvalidPayload($"A verifier id is 1 to {MaxVerifierId} lower-case letters, digits, dots, hyphens or underscores.");
        }

        if (recorded.Status == VerificationStatus.Passed && recorded.ExitCode != 0)
        {
            throw Reject.InvalidPayload("A receipt passes only with exit code 0.");
        }
    }
}
