using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>A message of the user. It opens a turn: everything up to the next user message belongs to it.</summary>
/// <param name="Seq">The message's position in the conversation.</param>
/// <param name="Message">What the user wrote.</param>
internal sealed record UserItem(long Seq, UserMessage Message) : BranchItem(Seq)
{
    /// <inheritdoc />
    public override ModelMessage Written => Message;
}
