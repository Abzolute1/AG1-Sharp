using Ag1.Domain.Policy;

namespace Ag1.Contracts.Tools;

/// <summary>
/// A tool call whose arguments passed the tool's schema. The arguments are the model's own, in canonical form:
/// nothing is added or defaulted, so their digest can be recomputed from the conversation alone.
/// </summary>
/// <param name="Entry">The tool.</param>
/// <param name="ArgsCanonical">The arguments as AG1-CJ1 bytes; exactly what the tool host will run.</param>
/// <param name="PreviewArgsCanonical">
/// For a tool that changes a file: the same arguments marked as a preview. Run in the read-only tier, they
/// compute the change without making it, which is where the diff an approver sees and the digests recorded
/// before the write come from. Null for every other tool.
/// </param>
/// <param name="TimeoutMs">How long this call may run.</param>
/// <param name="RuleArguments">The values of the arguments user rules may test.</param>
/// <param name="Origins">
/// For a tool with an egress path: the origins this call may reach through the Host, derived from its arguments
/// (design spec §7.6, "Host-mediated egress"). An approver is shown them, and a request to any other origin
/// is refused. Null for every other tool.
/// </param>
public sealed record PreparedToolCall(
    ToolCatalogEntry Entry,
    ReadOnlyMemory<byte> ArgsCanonical,
    ReadOnlyMemory<byte>? PreviewArgsCanonical,
    int TimeoutMs,
    IReadOnlyDictionary<string, string> RuleArguments,
    IReadOnlyList<string>? Origins = null)
{
    /// <summary>
    /// The state this call changes that may outlive the session: the tool's own, or, for a tool whose arguments decide
    /// it, this call's (a memory write is its scope's; plan revision 38, S3). Fixed rule F-4 reads it.
    /// </summary>
    public DurableState DurableState { get; init; } = Entry.DurableState;
}
