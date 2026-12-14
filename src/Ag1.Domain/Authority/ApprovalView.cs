using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>Everything an approver is shown about one action (design spec §7.10).</summary>
/// <param name="ApprovalId">The approval being asked for.</param>
/// <param name="ActionDigest">The digest of exactly this action; the answer must carry it back.</param>
/// <param name="Tool">The tool.</param>
/// <param name="Tier">The tier it would run in; null for a host-control action, which acts outside every tier.</param>
/// <param name="Effect">The tool's declared effect.</param>
/// <param name="Fields">The action itself, as labelled values.</param>
/// <param name="Reasons">Why it is asked.</param>
/// <param name="ExpiresUtc">When the request lapses.</param>
/// <param name="Tainted">Whether the session has taken in content from outside the workspace.</param>
public sealed record ApprovalView(
    ApprovalId ApprovalId,
    Sha256Digest ActionDigest,
    string Tool,
    ContainmentTier? Tier,
    ToolEffect Effect,
    IReadOnlyList<ApprovalField> Fields,
    IReadOnlyList<AskReason> Reasons,
    DateTimeOffset ExpiresUtc,
    bool Tainted)
{
    /// <summary>What is asked about: one of <see cref="ApprovalSubjects"/> (plan revision 19, S-P3-28).</summary>
    public string Subject { get; init; } = ApprovalSubjects.Operation;

    /// <summary>Where the session's untrusted content came from, as recorded (plan revision 83, C28); for display only.</summary>
    public IReadOnlyList<string> TaintSources { get; init; } = [];

    /// <summary>
    /// Whether the owner's setting "Approval cards: Small" (the owner's decision of 2026-12-13) lets this be approved from the small card:
    /// the answer then lists, truthfully, the fields it showed in full, which may be fewer than all (<see cref="ApprovalField.Accepted"/>).
    /// False, the owner's "Full" and anything that asks outside a session's Kernel, every field must be shown in full first, as before.
    /// </summary>
    public bool Small { get; init; }
}
