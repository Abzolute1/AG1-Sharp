using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// A count of everything a message holds, whichever wire it goes out on: every tail whole, every reasoning and opaque block as its text.
/// It is never below what either wire sends, and it is what a compile that is told of no wire counts with.
/// </summary>
internal sealed class NeutralCounter : WireCounter
{
    private NeutralCounter()
        : base(ImageWire.Anthropic)
    {
    }

    public static NeutralCounter Instance { get; } = new();

    /// <inheritdoc />
    public override bool SendsRecordedTails => true;

    /// <inheritdoc />
    protected override int TailTokens(TailItem? item, TailMessage tail, TailItem? previousTail, ContextBudget budget) => budget.EstimateTokens(tail.Text.Length);

    /// <inheritdoc />
    protected override int AnswerTokens(AssistantItem? item, AssistantMessage answer, ContextBudget budget) => budget.EstimateTokens(Projected.UnitsOf(answer));
}
