using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Subagents;

namespace Ag1.Kernel.Review;

/// <summary>
/// The end of a review (2026-12-10): its verdict stored whole, as an output of the reviewer's verdict call when it made one and as an
/// output of the <c>check</c> operation that asked for it; the reviewer's end on the session's stream; the goal's receipt of kind review,
/// whose output is that artifact and which carries the review's counts and its reason; and the check's result, which shows the standing
/// findings inline up to about <see cref="InlineBytes"/> bytes. The check succeeds whenever the review reached an outcome; a failed review
/// is a failed receipt, not a failed call.
/// </summary>
internal sealed class ReviewEnd
{
    /// <summary>The most of the standing findings the check's result shows inline, in UTF-8 bytes.</summary>
    public const int InlineBytes = 6 * 1024;

    private readonly ExecutionScope _parent;
    private readonly OperationRecord _operation;
    private readonly SessionJournal _child;
    private readonly SubagentId _id;
    private readonly VerdictDesk _desk;

    public ReviewEnd(ExecutionScope parent, OperationRecord operation, SessionJournal child, SubagentId id, VerdictDesk desk)
    {
        _parent = parent;
        _operation = operation;
        _child = child;
        _id = id;
        _desk = desk;
    }

    /// <summary>
    /// The check's outcome for <paramref name="verdict"/>, reached in <paramref name="requests"/> requests on the workspace as it was at
    /// <paramref name="before"/>.
    /// </summary>
    public async Task<KernelPlan> PlanAsync(ReviewVerdict verdict, int requests, Sha256Digest before)
    {
        IBlobStore blobs = _parent.Ports.Blobs;
        byte[] whole = Encoding.UTF8.GetBytes(verdict.Record(requests).GetRawText());
        BlobReference stored = await ReceiptStore.StoreAsync(blobs, whole).ConfigureAwait(false);
        EventPayload end;
        if (_desk.Latest is { } latest)
        {
            // The reviewer's own result: an output of its verdict call, as the journal requires of a child's result.
            ArtifactId own = ArtifactId.New(_parent.Ports.Ids);
            await _child.AppendAsync(new ArtifactRecorded(own, ArtifactKind.Output, stored.Digest, stored.Size, KernelTools.Verdict, latest.Operation, Selector: "verdict")).ConfigureAwait(false);
            end = new SubagentCompleted(_id, own, Clip((verdict.Passed ? "The review passed" : "The review failed: " + verdict.Reason) + "."));
        }
        else
        {
            end = new SubagentFailed(_id, Clip(verdict.Reason!));
        }

        ArtifactId shared = ArtifactId.New(_parent.Ports.Ids);
        Sha256Digest after = (await _parent.Ports.ToolHost.GetWorkspaceRevisionAsync(_parent.Record.SessionId, _parent.Record.WorkspaceId, WorkspaceRevisionMode.Content, CancellationToken.None).ConfigureAwait(false)).Revision;
        GoalRecord goal = _parent.Record.ActiveGoal!;
        var receipt = new VerificationRecorded(
            VerificationId.New(_parent.Ports.Ids),
            _operation.Id,
            ReviewCheck.Pinned.VerifierId,
            VerifierKind.Review,
            goal.ConfigDigest,
            ReviewPrompt.Digest,
            verdict.Passed ? 0 : 1,
            verdict.Passed ? VerificationStatus.Passed : VerificationStatus.Failed,
            before,
            after,
            shared,
            Baseline: false,
            ReleasedLeases: [],
            goal.Id,
            Review: Counts(verdict, requests));
        return new KernelPlan([end, .. ChildTaint.Returned(_child.Record, _parent.Record, _id, _operation.Id)], Result(verdict, shared))
        {
            // The verdict is the receipt's output, recorded first; the receipt is made in the batch that settles the check (R5).
            AfterOutcome = [new ArtifactRecorded(shared, ArtifactKind.Output, stored.Digest, stored.Size, KernelTools.Check, _operation.Id, Selector: ReviewRounds.Selector), receipt],
        };
    }

    /// <summary>What the receipt carries of <paramref name="verdict"/>: its counts and, unless it passed, its reason.</summary>
    private static ReviewResults Counts(ReviewVerdict verdict, int requests) => new(
        verdict.Standing.Count,
        verdict.Checked.Count,
        verdict.Unverified.Count,
        verdict.Call,
        Math.Min(requests, ReviewResults.MostRequests),
        verdict.Reason is { } reason ? (reason.Length <= ReviewResults.MaxReason ? reason : reason[..(ReviewResults.MaxReason - 3)] + "...") : null);

    private JsonElement Result(ReviewVerdict verdict, ArtifactId artifact) => CognitionJson.Build(writer =>
    {
        writer.WriteString("review", verdict.Passed ? "passed" : "failed");
        if (verdict.Reason is { } reason)
        {
            writer.WriteString("reason", reason);
        }

        writer.WriteStartArray("findings");
        int bytes = 0;
        int shown = 0;
        foreach (VerdictEntry finding in verdict.Standing)
        {
            int size = Encoding.UTF8.GetByteCount(finding.Requirement + finding.Evidence + finding.Difference + finding.RequirementAt + finding.EvidenceAt + finding.Command);
            if (bytes + size > InlineBytes)
            {
                break;
            }

            finding.Write(writer);
            bytes += size;
            shown++;
        }

        writer.WriteEndArray();
        if (shown < verdict.Standing.Count)
        {
            writer.WriteNumber("findingsNotShown", verdict.Standing.Count - shown);
        }

        writer.WriteNumber("checked", verdict.Checked.Count);
        writer.WriteNumber("dropped", verdict.Unverified.Count);
        writer.WriteString("artifact", TypedId.Format(artifact));
        writer.WriteString("subagent", TypedId.Format(_id));
        writer.WriteString("session", _child.Record.SessionId.ToString());
        writer.WriteString("next", verdict.Passed
            ? "The review passed."
            : verdict.Standing.Count > 0
                ? "Fix what the findings say, run the other checks again, and ask for another review. The whole verdict is the artifact."
                : "The review did not reach a verdict that can pass. Ask for another review; the whole record is the artifact.");
    });

    private static string Clip(string text) => text.Length <= ChildRun.SummaryUnits ? text : string.Create(CultureInfo.InvariantCulture, $"{text[..(ChildRun.SummaryUnits - 3)]}...");
}
