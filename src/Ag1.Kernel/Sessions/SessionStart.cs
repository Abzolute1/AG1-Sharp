using Ag1.Domain.Ids;
using Ag1.Domain.Policy;

namespace Ag1.Kernel.Sessions;

/// <summary>What is decided about a session before it exists (revision 19, B-P3-07; plan revision 26).</summary>
/// <param name="SessionId">Its id, when it was chosen first, for the question about its mode; otherwise a new one.</param>
/// <param name="Mode">Its own mode, kept for its life; null to follow the policy's mode at each admission.</param>
/// <param name="ModeApprovalId">For a mode looser than the policy's, the consumed approval that allowed it.</param>
public sealed record SessionStart(SessionId? SessionId = null, SessionMode? Mode = null, ApprovalId? ModeApprovalId = null);
