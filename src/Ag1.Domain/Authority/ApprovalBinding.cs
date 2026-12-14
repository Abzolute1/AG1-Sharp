using System.Runtime.InteropServices;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>
/// Everything an approval is bound to besides its identity (design spec SI-08): the exact action, and the
/// workspace and policy state in which the user saw it. Any difference at the moment of use voids the approval.
/// </summary>
/// <param name="ActionDigest">The exact action that was displayed.</param>
/// <param name="WorkspaceMutationSeq">The session's workspace mutation counter when the approval was requested.</param>
/// <param name="PolicyRevision">The policy revision when the approval was requested.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct ApprovalBinding(
    Sha256Digest ActionDigest,
    long WorkspaceMutationSeq,
    PolicyRevision PolicyRevision);
