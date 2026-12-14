using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>
/// An approver's answer. It carries the digest that was displayed, so an answer given to one action can never
/// be applied to another (design spec §7.10 rule 6), and the proof that every field was displayed in full
/// (revision 19, S-P3-42): without it an approval is refused.
/// </summary>
/// <param name="ApprovalId">The approval that was shown.</param>
/// <param name="ActionDigest">The digest that was shown.</param>
/// <param name="Decision">The answer.</param>
/// <param name="Displayed">For each field in view order, its <see cref="ApprovalField.DisplayDigest"/>, once shown in full; null when none was reported.</param>
/// <param name="ForSession">
/// For a full-rights question, or a web fetch's question about a new site (2026-12-03): the approver also allowed every later such
/// command, or every later fetch from that site, for the rest of the session; ignored for any other question and decision.
/// </param>
/// <param name="Reason">With a denial of a plan, what the approver said of it (2026-12-10); null otherwise.</param>
/// <param name="Unattended">
/// With a denial (2026-12-11): nobody was at the client to decide, which denied so as not to keep an unattended run waiting; nobody
/// said no. Ignored with an approval.
/// </param>
public sealed record ApprovalAnswer(ApprovalId ApprovalId, Sha256Digest ActionDigest, ApprovalDecision Decision, IReadOnlyList<Sha256Digest>? Displayed = null, bool ForSession = false, string? Reason = null, bool Unattended = false);
