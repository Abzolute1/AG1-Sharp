using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// What the model is told of a goal's evidence (audit of 2026-12-02, G8): for each pinned verifier, its latest receipt,
/// that receipt's status, and whether it is still current, with the exact <c>check</c> that would renew it. The tail
/// shows it before every request and a refused <c>complete</c> names it, so that the model can act instead of guessing.
/// </summary>
internal static class GoalEvidence
{
    /// <summary>The call that runs <paramref name="pinned"/>, as the model writes it: <c>check {"kind":"test","verifier":"dotnet"}</c>.</summary>
    public static string CheckCall(PinnedVerifier pinned) =>
        pinned.Kind == VerifierKind.Review ? "check {\"kind\":\"review\"}"
        : "check {\"kind\":\"" + Verification.KindWords.Word(pinned.Kind) + "\",\"verifier\":\"" + pinned.Profile + "\"}";

    /// <summary>
    /// Why <paramref name="receipt"/> cannot stand as current evidence, in words; null when nothing known makes it stale.
    /// The commit still compares it with the revision it computes then.
    /// </summary>
    public static string? Staleness(GoalRecord goal, VerificationRecorded receipt) =>
        receipt.SourceRevisionBefore != receipt.SourceRevisionAfter ? "its own run changed the sources"
        : goal.ChangedSince(receipt) ? "the workspace was changed after it ran"
        : null;

    /// <summary>
    /// One line per pinned verifier (G8): its id, its latest receipt with status and currency, and the check to run when
    /// it has none or it is stale. Each line keeps one form, so that it reads the same from one request to the next.
    /// </summary>
    public static IReadOnlyList<string> Lines(GoalRecord goal) =>
    [
        .. goal.Started.Verifiers.Select(pinned => goal.LatestReceipt(pinned.VerifierId) is not { } receipt
            ? $"{pinned.VerifierId}: no receipt yet - run {CheckCall(pinned)}"
            : Staleness(goal, receipt) is { } stale
                ? $"{pinned.VerifierId}: {TypedId.Format(receipt.ReceiptId)} {CognitionJson.Word(receipt.Status)}, stale ({stale}) - run {CheckCall(pinned)} again"
                : $"{pinned.VerifierId}: {TypedId.Format(receipt.ReceiptId)} {CognitionJson.Word(receipt.Status)}, current"),
    ];
}
