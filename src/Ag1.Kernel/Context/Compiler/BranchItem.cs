using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// One message of a session's conversation as the compiler sees it: the message exactly as it was written and
/// recorded, with what the compiler needs to know to move it out of the projection without losing it. The
/// branch is the backing store's view; the compiler never changes it.
/// </summary>
/// <param name="Seq">The message's position in the conversation: unique, and increasing along the branch.</param>
internal abstract record BranchItem(long Seq)
{
    /// <summary>
    /// The message as it was written. This object is what the model is sent while the ledger says nothing
    /// else; it is never built again from anything (design spec §7.12.5, CV-8).
    /// </summary>
    public abstract ModelMessage Written { get; }
}
