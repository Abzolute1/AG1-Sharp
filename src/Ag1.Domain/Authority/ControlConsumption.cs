using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>
/// A granted host-control approval, to be spent in the batch that applies its action (design spec P3.5 batch
/// 3, S-P3-28; plan revisions 23 and 25). The journal refuses it once used, after its 30 seconds, under another
/// policy, or for another digest.
/// </summary>
/// <param name="ApprovalId">The approval.</param>
/// <param name="ActionDigest">The digest of the action as it was shown, which the applied action must have.</param>
public sealed record ControlConsumption(ApprovalId ApprovalId, Sha256Digest ActionDigest);
