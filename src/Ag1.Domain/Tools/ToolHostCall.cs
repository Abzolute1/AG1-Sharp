using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tools;

/// <summary>
/// One tool execution as it is handed to a tool host (design spec §7.5 <c>tool.execute</c>). The tool host
/// runs exactly the argument bytes it is given, after checking that they hash to <see cref="ArgsDigest"/>.
/// </summary>
/// <param name="SessionId">The session the call is made for.</param>
/// <param name="WorkspaceId">The session's workspace.</param>
/// <param name="Tier">The tier the call runs in; it selects the tool host.</param>
/// <param name="OperationId">The operation, already journaled as started.</param>
/// <param name="TicketId">The ticket that was consumed to start it.</param>
/// <param name="Tool">The tool's name.</param>
/// <param name="ArgsCanonical">The arguments as AG1-CJ1 bytes.</param>
/// <param name="ArgsDigest"><c>SHA-256(tool ‖ 0x00 ‖ argsCanonical)</c>.</param>
/// <param name="ActionDigest">The digest of the authorised action, carried for the receipt.</param>
/// <param name="TimeoutMs">How long the tool may run.</param>
public sealed record ToolHostCall(
    SessionId SessionId,
    WorkspaceId WorkspaceId,
    ContainmentTier Tier,
    OperationId OperationId,
    TicketId TicketId,
    string Tool,
    ReadOnlyMemory<byte> ArgsCanonical,
    Sha256Digest ArgsDigest,
    Sha256Digest ActionDigest,
    int TimeoutMs)
{
    /// <summary>For a tool that starts a process, the digest of exactly what it may start (plan revision 29).</summary>
    public Sha256Digest? CommandDigest { get; init; }
}
