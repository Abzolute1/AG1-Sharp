namespace Ag1.Domain.Authority;

/// <summary>
/// A question for the owner about one decision (plan revision 46, design notes R6): its
/// subject, the action digest the journal recomputes, the policy it is asked under, and what the owner is shown.
/// </summary>
/// <param name="Subject">The subject, one of <see cref="ApprovalSubjects"/>.</param>
/// <param name="ActionDigest">The digest an approval of it pays for (D9).</param>
/// <param name="PolicyRevision">The policy it is asked under.</param>
/// <param name="Fields">What the owner is shown, in order.</param>
public sealed record OwnerQuestion(string Subject, Primitives.Sha256Digest ActionDigest, PolicyRevision PolicyRevision, IReadOnlyList<ApprovalField> Fields);
