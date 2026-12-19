using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>An answer of the model: text, reasoning and tool calls.</summary>
/// <param name="Seq">The message's position in the conversation.</param>
/// <param name="Message">The answer as it was written.</param>
/// <param name="Payloads">
/// For each tool call whose arguments are stored as an artifact, by the call's id: where they are. Only such a
/// call's arguments can be replaced by a reference (R2).
/// </param>
internal sealed record AssistantItem(long Seq, AssistantMessage Message, IReadOnlyDictionary<string, PayloadRef> Payloads) : BranchItem(Seq)
{
    public AssistantItem(long seq, AssistantMessage message)
        : this(seq, message, System.Collections.Frozen.FrozenDictionary<string, PayloadRef>.Empty)
    {
    }

    /// <inheritdoc />
    public override ModelMessage Written => Message;

    /// <summary>
    /// The output tokens the provider counted for the response this answer was worded from, when it reported them: what a replayed
    /// reasoning block of it cost (audit 2026-12-02, V8). Null when none were reported.
    /// </summary>
    public int? OutputTokens { get; init; }
}
