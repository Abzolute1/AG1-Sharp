using Ag1.Domain.Ids;

namespace Ag1.Kernel.Sessions;

/// <summary>One artifact's lease as the session's events left it.</summary>
/// <param name="ArtifactId">The leased artifact.</param>
/// <param name="Minutes">How long the latest grant lasts.</param>
/// <param name="ExpiresUtc">The journal's stamped time of the latest grant plus its minutes.</param>
/// <param name="Active">Whether it has not been released or expired.</param>
internal sealed record LeaseRecord(ArtifactId ArtifactId, int Minutes, DateTimeOffset ExpiresUtc, bool Active);
