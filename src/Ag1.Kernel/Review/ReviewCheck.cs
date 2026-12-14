using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Tools;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Review;

/// <summary>
/// A <c>check</c> of kind review (2026-12-10): one read-only operation that the Kernel runs itself, a reviewer in a session of its own
/// between the operation's start and its outcome (<see cref="ReviewRun"/>). Refused, running nothing, when there is no goal to review or
/// when another verifier the goal pinned has no passed receipt that still stands for the files: a review of work that does not build or
/// pass its tests would spend its twenty minutes on what the tests already say.
/// </summary>
internal static class ReviewCheck
{
    /// <summary>The operation of the review <paramref name="call"/> asks for, with its refusal when it cannot run now.</summary>
    public static OperationRequest Request(ExecutionScope scope, ToolCallBlock call, PreparedToolCall prepared)
    {
        var request = new OperationRequest(
            prepared.Entry.Name,
            prepared.Entry,
            call.Id,
            prepared.ArgsCanonical,
            ToolEffect.Read,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            prepared.TimeoutMs,
            prepared.RuleArguments,
            Target: null,
            Describe: static () => [new ApprovalField("Review", "an independent review of the goal's work, read-only, in a session of its own")])
        {
            Review = true,
        };
        // A review that cannot run is a check that cannot: one read-only check.refused operation that runs nothing (plan revision 41, R7).
        return Refusal(scope.Record) is { } refused ? request with { Kind = KernelTools.CheckRefusedKind, Refusal = refused, Review = false } : request;
    }

    /// <summary>The verifier a rigorous goal pins for its review: the one verifier of its kind, its id and profile the kind's word.</summary>
    public static PinnedVerifier Pinned { get; } = new(VerifierKinds.Review, VerifierKinds.Review, VerifierKind.Review, ReviewPrompt.Digest);

    /// <summary>Why a review cannot run now, or null.</summary>
    public static ToolException? Refusal(SessionRecord record)
    {
        if (record.ActiveGoal is not { } goal)
        {
            return new ToolException(ErrorCodes.GoalPhaseInvalid, "A review checks a goal's work, and this session has no goal; nothing was run.");
        }

        if (!goal.Started.Verifiers.Any(static pinned => pinned.Kind == VerifierKind.Review))
        {
            return new ToolException(ErrorCodes.VerifierUnavailable, "This goal did not pin a review, which only a goal started as rigorous does; nothing was run.");
        }

        string[] open = [.. goal.Started.Verifiers
            .Where(static pinned => pinned.Kind != VerifierKind.Review)
            .Select(pinned => (pinned.VerifierId, Receipt: goal.LatestReceipt(pinned.VerifierId)))
            .Where(entry => entry.Receipt is not { Status: VerificationStatus.Passed } || goal.ChangedSince(entry.Receipt))
            .Select(static entry => entry.Receipt is null ? entry.VerifierId + " (not run)" : entry.VerifierId + (entry.Receipt.Status == VerificationStatus.Passed ? " (passed before the latest change)" : " (did not pass)"))];
        return open.Length == 0
            ? null
            : new ToolException(
                ErrorCodes.VerifierUnavailable,
                $"A review runs only once every other verifier of the goal has a current pass, and these have none: {string.Join(", ", open)}. Nothing was run: check them after your last change, then ask for the review.");
    }
}
