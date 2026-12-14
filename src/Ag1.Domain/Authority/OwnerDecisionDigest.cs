using System.Text.Json;
using Ag1.Domain.Canonical;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>
/// The action digests of the owner decisions of journal schema 6 (design spec P4.4, plan revision 35,
/// design notes D9): the Host asks the user with one of these digests, and the journal
/// recomputes it from the change the approval pays for, so an approval can pay only for the decision it showed.
/// Each digest is SHA-256 of a canonical JSON object naming its subject and what it is about.
/// </summary>
public static class OwnerDecisionDigest
{
    /// <summary>
    /// <c>goal.resume</c>: resuming <paramref name="goal"/>, stalled for <paramref name="reason"/> (<c>Paused</c> when the owner paused it),
    /// with the new <paramref name="limits"/> when it is given them (row D-P8-115): tokens, milliseconds of work, tool calls and model
    /// requests, a dimension without a limit at its type's largest value. Without limits the digest is the one schema 6 computed.
    /// </summary>
    public static Sha256Digest Resume(GoalId goal, string reason, (long Tokens, long WallClockMs, int ToolCalls, int ModelRequests)? limits = null) =>
        Of(ApprovalSubjects.GoalResume, writer =>
        {
            writer.WriteString("goalId", TypedId.Format(goal));
            if (limits is { } set)
            {
                writer.WriteStartObject("limits");
                writer.WriteNumber("modelRequests", set.ModelRequests);
                writer.WriteNumber("tokens", set.Tokens);
                writer.WriteNumber("toolCalls", set.ToolCalls);
                writer.WriteNumber("wallClockMs", set.WallClockMs);
                writer.WriteEndObject();
            }

            writer.WriteString("reason", reason);
        });

    /// <summary><c>goal.review</c>: accepting or returning <paramref name="goal"/> after the review whose payload digest is <paramref name="review"/>.</summary>
    public static Sha256Digest Review(GoalId goal, bool accept, Sha256Digest review) =>
        Of(ApprovalSubjects.GoalReview, writer =>
        {
            writer.WriteString("decision", accept ? "accept" : "return");
            writer.WriteString("goalId", TypedId.Format(goal));
            writer.WriteString("review", review.ToString());
        });

    /// <summary><c>budget.resolve</c>: reviewing the unresolved <paramref name="reservations"/> of <paramref name="goal"/>, in any order.</summary>
    public static Sha256Digest Resolve(GoalId goal, IEnumerable<ReservationId> reservations) =>
        Of(ApprovalSubjects.BudgetResolve, writer =>
        {
            writer.WriteString("goalId", TypedId.Format(goal));
            writer.WriteStartArray("reservations");
            foreach (string id in reservations.Select(static r => TypedId.Format(r)).Order(StringComparer.Ordinal))
            {
                writer.WriteStringValue(id);
            }

            writer.WriteEndArray();
        });

    /// <summary><c>undo</c>: restoring the before-image of <paramref name="operation"/>, whose file now has <paramref name="after"/>.</summary>
    public static Sha256Digest Undo(OperationId operation, Sha256Digest after) =>
        Of(ApprovalSubjects.Undo, writer =>
        {
            writer.WriteString("after", after.ToString());
            writer.WriteString("operationId", TypedId.Format(operation));
        });

    /// <summary><c>verifier.activate</c>: pinning the verifier <paramref name="verifierId"/> with the definition <paramref name="definition"/>.</summary>
    public static Sha256Digest Activate(string verifierId, Sha256Digest definition) =>
        Of(ApprovalSubjects.VerifierActivate, writer =>
        {
            writer.WriteString("definition", definition.ToString());
            writer.WriteString("verifierId", verifierId);
        });

    private static Sha256Digest Of(string subject, Action<Utf8JsonWriter> members)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            members(writer);
            writer.WriteString("subject", subject);
            writer.WriteEndObject();
        }

        return Sha256Digest.Compute(CanonicalJson.Canonicalize(buffer.ToArray()));
    }
}
