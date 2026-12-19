using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>An owner prompt or an update to a running turn.</summary>
/// <param name="Seq">The message's position in the conversation.</param>
/// <param name="Message">What the user wrote.</param>
internal sealed record UserItem(long Seq, UserMessage Message) : BranchItem(Seq)
{
    /// <summary>An update keeps its turn's original prompt and preceding tool history together.</summary>
    public bool IsUpdate { get; init; }

    /// <inheritdoc />
    public override ModelMessage Written => Message;
}
