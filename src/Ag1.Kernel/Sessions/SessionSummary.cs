using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;

namespace Ag1.Kernel.Sessions;

/// <summary>A session as it stands, for whoever shows or lists it.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="WorkspaceId">Its workspace.</param>
/// <param name="State">Active, suspended or closed.</param>
/// <param name="Tainted">Whether it has taken in content from outside the workspace.</param>
/// <param name="Turns">How many turns it has had.</param>
/// <param name="PolicyRevision">The policy revision it last ran under.</param>
public sealed record SessionSummary(SessionId SessionId, WorkspaceId WorkspaceId, SessionState State, bool Tainted, int Turns, PolicyRevision PolicyRevision)
{
    /// <summary>The session's own mode; null when it follows the policy's (revision 19, B-P3-07).</summary>
    public SessionMode? Mode { get; init; }
}
