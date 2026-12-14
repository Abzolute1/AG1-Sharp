using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The OpenAI-compatible wire's counts (audit 2026-12-02, V8; <c>OpenAiRequest</c>): opaque blocks are never sent back, and reasoning is
/// not either, so it costs nothing, unless the profile's reasoning wire requires every earlier answer's reasoning back as its
/// <c>reasoning_content</c> (provider setup of 2026-12-03; DeepSeek), and then it costs its text; an answer with neither text nor calls is
/// left out; of the harness's states only the live one is sent, and it is part of the fixed cost, so a recorded tail costs nothing, except
/// to a server on the owner's machine or network, which is sent every state where it stood (the prompt-cache finding of 2026-12-11): the
/// first of a user's turn whole, each later one as the sections that changed since the one before (<see cref="TailText"/>).
/// </summary>
internal sealed class OpenAiCounter : WireCounter
{
    private readonly bool _replays;
    private readonly bool _opaque;
    private readonly bool _keepsStates;

    private OpenAiCounter(bool replays, bool opaque = false, ImageWire images = ImageWire.OpenAi, bool keepsStates = false)
        : base(images) => (_replays, _opaque, _keepsStates) = (replays, opaque, keepsStates);

    /// <summary>The counts of the wire that sends no reasoning back.</summary>
    public static OpenAiCounter Instance { get; } = new(replays: false);

    /// <summary>The counts of the wire that sends every earlier answer's reasoning back.</summary>
    public static OpenAiCounter Replaying { get; } = new(replays: true);

    /// <summary>
    /// The counts of the native OpenAI Responses and Gemini wires (native adapters of 2026-12-03): like this one, but an answer's opaque
    /// blocks, the reasoning items and thought signatures those wires send back verbatim, cost their JSON.
    /// </summary>
    public static OpenAiCounter Opaque { get; } = new(replays: false, opaque: true);

    /// <summary>The counts of the Gemini wire: as <see cref="Opaque"/>, with Gemini's rule for images (images of 2026-12-04).</summary>
    public static OpenAiCounter GeminiOpaque { get; } = new(replays: false, opaque: true, ImageWire.Gemini);

    /// <summary>The counts of a server on this PC or the owner's network: as <see cref="Instance"/>, with a local projector's rule for images.</summary>
    public static OpenAiCounter Local { get; } = new(replays: false, images: ImageWire.Local, keepsStates: true);

    /// <summary>As <see cref="Replaying"/>, for a server on this PC or the owner's network.</summary>
    public static OpenAiCounter LocalReplaying { get; } = new(replays: true, images: ImageWire.Local, keepsStates: true);

    /// <summary>As <see cref="Local"/>, for a window below <c>ProviderProfile.KeepsStatesFromWindow</c>: only the live state is sent.</summary>
    public static OpenAiCounter LocalLiveState { get; } = new(replays: false, images: ImageWire.Local);

    /// <summary>As <see cref="LocalReplaying"/>, for a window below <c>ProviderProfile.KeepsStatesFromWindow</c>: only the live state is sent.</summary>
    public static OpenAiCounter LocalReplayingLiveState { get; } = new(replays: true, images: ImageWire.Local);

    /// <inheritdoc />
    public override bool SendsRecordedTails => _keepsStates;

    /// <inheritdoc />
    public override int? WholeTailAfter => _keepsStates ? TailText.LocalWholeAfter : null;

    /// <inheritdoc />
    protected override int TailTokens(TailItem? item, TailMessage tail, TailItem? previousTail, ContextBudget budget) =>
        !_keepsStates ? 0 : budget.EstimateTokens(item is null || previousTail is null ? tail.Text.Length : item.UnitsAfter(previousTail, lines: true));

    /// <inheritdoc />
    public override bool WritesChangedLines => _keepsStates;

    /// <inheritdoc />
    protected override int AnswerTokens(AssistantItem? item, AssistantMessage answer, ContextBudget budget)
    {
        int units = VisibleUnits(answer);
        int reasoning = _replays ? answer.Blocks.Sum(static block => block is ThinkingBlock thought ? thought.Text.Length : 0) : 0;
        reasoning += _opaque ? answer.Blocks.Sum(static block => block is OpaqueBlock opaque ? opaque.Json.Length : 0) : 0;
        return units == 0 ? 0 : budget.EstimateTokens(units + reasoning);
    }
}
