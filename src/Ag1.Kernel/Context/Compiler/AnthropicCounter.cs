using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The Anthropic wire's counts (audit 2026-12-02, V8; <c>AnthropicRequest</c>). A recorded tail stands where it was sent: the first of
/// a user's turn whole, each later one as the sections that changed since the one before (<see cref="TailText"/>), or whole as a
/// turn-scoped system message under the profile's flag. A thinking block is sent with its signature only; a replayed one costs what the
/// provider counted for it — the answer's recorded output tokens less the estimate of its visible text and calls — and never less than
/// the estimate of its text, which is all there is to go by when no output count was recorded. An opaque block is counted as its JSON.
/// </summary>
internal sealed class AnthropicCounter : WireCounter
{
    private readonly bool _turnScoped;

    private AnthropicCounter(bool turnScoped)
        : base(ImageWire.Anthropic) => _turnScoped = turnScoped;

    /// <summary>States written in the user's turn, later ones with what changed.</summary>
    public static AnthropicCounter InTurn { get; } = new(turnScoped: false);

    /// <summary>States written whole as turn-scoped system messages.</summary>
    public static AnthropicCounter TurnScoped { get; } = new(turnScoped: true);

    /// <inheritdoc />
    public override bool SendsRecordedTails => true;

    /// <inheritdoc />
    protected override int TailTokens(TailItem? item, TailMessage tail, TailItem? previousTail, ContextBudget budget) =>
        budget.EstimateTokens(_turnScoped || item is null || previousTail is null ? tail.Text.Length : item.UnitsAfter(previousTail));

    /// <inheritdoc />
    protected override int AnswerTokens(AssistantItem? item, AssistantMessage answer, ContextBudget budget)
    {
        int visible = budget.EstimateTokens(VisibleUnits(answer));
        int reasoningUnits = 0;
        foreach (AssistantBlock block in answer.Blocks)
        {
            reasoningUnits += block switch
            {
                ThinkingBlock { Signature: not null } thinking => thinking.Text.Length,
                OpaqueBlock opaque => opaque.Json.Length,
                _ => 0,
            };
        }

        if (reasoningUnits == 0 && !answer.Blocks.Any(static block => block is ThinkingBlock { Signature: not null }))
        {
            return visible;
        }

        int written = budget.EstimateTokens(reasoningUnits);
        int counted = item?.OutputTokens is { } output ? Math.Max(0, output - visible) : 0;
        return visible + Math.Max(written, counted);
    }
}
