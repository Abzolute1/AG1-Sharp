using Ag1.Contracts.Model;
using Ag1.Domain.Providers;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// What a message costs on the wire a request goes out on (audit 2026-12-02, V8): the estimate counts exactly what that wire sends
/// and nothing it leaves out. The counter is chosen by the profile's protocol and handed to the compile in its options, so the
/// compile stays a pure function of what it is given. Every count is the budget's estimate of the UTF-16 units sent, except a
/// replayed reasoning block on the Anthropic wire, which costs what the provider counted for it where that is recorded.
/// </summary>
internal abstract class WireCounter
{
    private protected WireCounter(ImageWire images) => Images = images;

    /// <summary>Small local windows also need the chat template around each call and its reply.</summary>
    internal const int TemplateTokensPerMessage = 16;

    /// <summary>Whose rule an image's estimate follows on this wire (images of 2026-12-04, <see cref="ImageCost"/>).</summary>
    public ImageWire Images { get; }

    /// <summary>The counter of the wire <paramref name="profile"/> sends on.</summary>
    public static WireCounter For(ProviderProfile profile) => profile.Protocol switch
    {
        ProviderProtocol.Anthropic => profile.TurnScopedTails ? AnthropicCounter.TurnScoped : AnthropicCounter.InTurn,
        ProviderProtocol.OpenAiResponses => OpenAiCounter.Opaque,
        ProviderProtocol.Gemini => OpenAiCounter.GeminiOpaque,
        _ when profile.KeepsHarnessStates => RequiresReasoning(profile) ? OpenAiCounter.LocalReplaying : OpenAiCounter.Local,
        _ when profile.SelfHosted => RequiresReasoning(profile) ? OpenAiCounter.LocalReplayingLiveState : OpenAiCounter.LocalLiveState,
        _ => RequiresReasoning(profile) ? OpenAiCounter.Replaying : OpenAiCounter.Instance,
    };

    /// <summary>
    /// Whether the profile's provider refuses a request whose earlier answers lack their reasoning (provider setup of 2026-12-03): then
    /// reasoning is never taken off an answer the projection still shows, neither by R3 nor by a rebase, and it is counted as sent.
    /// </summary>
    public static bool RequiresReasoning(ProviderProfile profile) =>
        profile.Protocol == ProviderProtocol.OpenAiCompat && profile.Reasoning?.Replay == ReasoningReplay.ReasoningContentWithTools;

    /// <summary>Whether the wire sends the tails earlier requests recorded; the OpenAI-compatible one sends only the live tail (V1).</summary>
    public abstract bool SendsRecordedTails { get; }

    /// <summary>
    /// When a recorded tail is written whole again: once the last whole one stands more than this many units back (<see cref="TailText.InPlace"/>);
    /// null when never.
    /// </summary>
    public virtual int? WholeTailAfter => null;

    /// <summary>
    /// Whether a recorded tail is written with a changed section as its lines added and gone when shorter (<see cref="TailText.Lines"/>,
    /// the wire that keeps every state in place) rather than whole (<see cref="TailText.Of"/>).
    /// </summary>
    public virtual bool WritesChangedLines => false;

    /// <summary>
    /// The estimated tokens of <paramref name="message"/>, the form of <paramref name="item"/> in the projection, on this wire. A recorded
    /// tail after <paramref name="previousTail"/>, the tail before it in the same user turn that the projection still shows, costs what
    /// the wire writes for it after that one; nothing in the projection costs nothing.
    /// </summary>
    public int Tokens(BranchItem item, ModelMessage? message, TailItem? previousTail, ContextBudget budget) => message switch
    {
        null => 0,
        UserMessage user => budget.EstimateTokens(ResultUnits(user.Text, budget) + ImageUnits(user)),
        TailMessage tail => TailTokens(item as TailItem, tail, previousTail, budget),
        // The assistant's arguments and the result text are counted separately. The model's
        // delimiters around both sides add up in a parallel batch before calibration can react.
        ToolResultMessage result => budget.EstimateTokens(ResultUnits(result.Content, budget) + ImageUnits(result.Images))
            + (budget.SmallLocalWindow && Images == ImageWire.Local ? 2 * TemplateTokensPerMessage : 0),
        AssistantMessage answer => AnswerTokens(item as AssistantItem, answer, budget),
        _ => 0,
    };

    /// <summary>
    /// A small local window can receive dense data in a paste or several tool replies before
    /// calibration sees their cost. Include the extra units on both local chat templates.
    /// </summary>
    internal int ResultUnits(string text, ContextBudget budget) =>
        budget.SmallLocalWindow && Images == ImageWire.Local ? LocalTextUnits(text) : text.Length;

    /// <summary>Use the same allowance in live messages and when expanding archives for a summary.</summary>
    internal static int LocalTextUnits(string text)
    {
        if (text.Length < 256)
        {
            return text.Length;
        }

        int digits = 0;
        int singletons = 0;
        int extra = 0;
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            if (char.IsAsciiDigit(character))
            {
                digits++;
            }
            else if (!char.IsAscii(character))
            {
                // Three units pay for one token. Wide scripts and supplementary characters
                // can each take several pieces, even inside otherwise ordinary log lines.
                extra += char.IsSurrogate(character) ? 3 : character >= '\u0800' ? 2 : 1;
            }
            else if (index > 0 && index + 1 < text.Length && char.IsAsciiDigit(text[index - 1])
                && char.IsAsciiDigit(text[index + 1]))
            {
                // A lone letter in a hash, a date separator or a space between numbers can
                // each form a separate token. Count it once, only in digit-heavy text.
                singletons++;
            }
        }

        int numeric = digits > text.Length / 8 ? (digits + singletons) * (ContextBudget.UnitsPerToken - 1) : 0;
        return text.Length + extra + numeric;
    }

    /// <summary>
    /// The units a message's images stand for on this wire: each image's tokens by the wire's published rule, as units the budget turns
    /// back into those tokens, so that the calibration applies to them as to the words around them.
    /// </summary>
    public int ImageUnits(UserMessage user) => ImageUnits(user.Images);

    /// <summary>The units of <paramref name="images"/>, of a user's message or of a tool's result (row D-P8-106), on this wire.</summary>
    public int ImageUnits(IReadOnlyList<ImagePart>? images) =>
        images is { Count: > 0 } ? images.Sum(image => ImageCost.Tokens(Images, image) * ContextBudget.UnitsPerToken) : 0;

    /// <summary>What a recorded tail costs.</summary>
    protected abstract int TailTokens(TailItem? item, TailMessage tail, TailItem? previousTail, ContextBudget budget);

    /// <summary>What an answer costs: what the wire sends of it.</summary>
    protected abstract int AnswerTokens(AssistantItem? item, AssistantMessage answer, ContextBudget budget);

    /// <summary>The UTF-16 units of an answer's visible part: its text and its calls' ids, names and argument text.</summary>
    protected static int VisibleUnits(AssistantMessage answer)
    {
        int units = 0;
        foreach (AssistantBlock block in answer.Blocks)
        {
            units += block switch
            {
                TextBlock text => text.Text.Length,
                ToolCallBlock call => call.Id.Length + call.Name.Length + Math.Max(2, call.ArgumentsText.Length),
                _ => 0,
            };
        }

        return units;
    }
}
