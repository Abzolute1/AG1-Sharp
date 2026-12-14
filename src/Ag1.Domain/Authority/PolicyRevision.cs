using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>
/// Identifies one exact policy: the digest of its canonical form. An approval is bound to the revision under
/// which it was requested, so changing the policy voids it (design spec SI-08).
/// </summary>
public readonly record struct PolicyRevision(Sha256Digest Digest)
{
    /// <inheritdoc />
    public override string ToString() => Digest.ToString();
}
