using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Ports;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Verification;

namespace Ag1.Kernel.Goals;

/// <summary>
/// Completion's comparison of test totals with the baseline (audit of 2026-12-02, G2): a cited test receipt of a built-in
/// profile that reports totals, whose run ran fewer tests than the goal's first baseline receipt of the same verifier,
/// is evidence of fewer tests, not of passing ones. Deleting, skipping or deselecting a failing test is the cheapest way
/// to a green run, and the protected globs cannot name every place a test lives (Rust's inline tests among them). Such a
/// completion goes to the user's review as <see cref="ReviewReason.VerifierInputsModified"/> unless the goal allows test changes.
/// </summary>
internal static class BaselineTotals
{
    /// <summary>The pinned verifiers among <paramref name="cited"/> whose run ran fewer tests than at the goal's baseline.</summary>
    public static async Task<IReadOnlyList<string>> FewerAsync(SessionRecord record, IBlobStore blobs, GoalRecord goal, IReadOnlyList<VerificationRecorded> cited)
    {
        var fewer = new List<string>();
        foreach (VerificationRecorded receipt in cited.Where(static receipt => receipt.Kind == VerifierKind.Test))
        {
            IReadOnlyList<string> patterns = goal.Started.Verifiers.FirstOrDefault(pinned => string.Equals(pinned.VerifierId, receipt.VerifierId, StringComparison.Ordinal)) is { } pinned
                ? TestTotals.PatternsOf(pinned.Profile)
                : [];
            VerificationRecorded? baseline = record.Receipts.FirstOrDefault(earlier => earlier.GoalId == goal.Id && earlier.Baseline && string.Equals(earlier.VerifierId, receipt.VerifierId, StringComparison.Ordinal));
            if (patterns.Count == 0 || baseline is null || baseline.ReceiptId == receipt.ReceiptId)
            {
                continue;
            }

            long? then = TestTotals.Of(patterns, await OutputAsync(record, blobs, baseline).ConfigureAwait(false));
            long? now = TestTotals.Of(patterns, await OutputAsync(record, blobs, receipt).ConfigureAwait(false));
            if (then is { } before && (now is not { } after || after < before))
            {
                // A run whose count cannot be read, where the baseline's could, is no proof that the tests are all there.
                fewer.Add(receipt.VerifierId);
            }
        }

        return fewer;
    }

    private static async Task<string> OutputAsync(SessionRecord record, IBlobStore blobs, VerificationRecorded receipt) =>
        record.Shelf.Artifact(receipt.OutputArtifact) is { } artifact
            ? Encoding.UTF8.GetString(await ReceiptStore.ReadAsync(blobs, artifact.Sha256, CancellationToken.None).ConfigureAwait(false))
            : string.Empty;
}
