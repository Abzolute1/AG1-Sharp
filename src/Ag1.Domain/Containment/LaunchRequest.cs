using Ag1.Domain.Ids;

namespace Ag1.Domain.Containment;

/// <summary>A request to start one executable inside a containment tier (design spec P2.4 contract 6).</summary>
/// <param name="Tier">The tier; it decides the token and the default limits.</param>
/// <param name="WorkspaceId">The granted workspace the process acts on.</param>
/// <param name="SessionId">The session; its scratch directory is the child's current directory.</param>
/// <param name="Executable">
/// A bare file name resolved on the launcher's search path, or an absolute path. Never resolved against the
/// workspace or the working directory.
/// </param>
/// <param name="Arguments">The arguments, one per element; the launcher quotes them.</param>
/// <param name="TimeoutMs">Wall-clock limit in milliseconds; the job is terminated when it passes.</param>
/// <param name="ResourceCaps">Tighter limits than the tier's default, or null for the default.</param>
/// <param name="Variables">
/// Variables added to the child's environment after the allowlisted block of SI-04, or null for none (plan revision 107,
/// design notes C6). They may not replace a variable of that block, and are never journaled.
/// </param>
/// <param name="Role">
/// Which of the workspace's containers the process runs in: its tier's own, or the write tier's verifiers'
/// (audit 2026-12-02, C1).
/// </param>
public sealed record LaunchRequest(
    ContainmentTier Tier,
    WorkspaceId WorkspaceId,
    SessionId SessionId,
    string Executable,
    IReadOnlyList<string> Arguments,
    int TimeoutMs,
    ResourceCaps? ResourceCaps = null,
    IReadOnlyDictionary<string, string>? Variables = null,
    ContainerRole Role = ContainerRole.Tier)
{
    /// <summary>The longest wall-clock limit any launch may ask for: 24 hours (background jobs).</summary>
    public const int MaxTimeoutMs = 24 * 60 * 60 * 1000;
}
