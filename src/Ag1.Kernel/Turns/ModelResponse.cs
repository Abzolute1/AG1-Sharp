using Ag1.Contracts.Model;

namespace Ag1.Kernel.Turns;

/// <summary>One complete answer of the model, assembled from its stream.</summary>
/// <param name="Message">The assistant message: text, thinking and tool calls in the order they began.</param>
/// <param name="Stop">Why the answer ended.</param>
/// <param name="InputTokens">Input tokens the provider counted.</param>
/// <param name="OutputTokens">Output tokens the provider counted.</param>
/// <param name="Error">The error the provider reported in the stream, if it did.</param>
/// <param name="CachedInputTokens">The part of <paramref name="InputTokens"/> the provider read from its cache.</param>
/// <param name="CacheWriteTokens">The part of <paramref name="InputTokens"/> the provider wrote to its cache (cost meter of 2026-12-03).</param>
/// <param name="CacheWriteLongTokens">The part of <paramref name="CacheWriteTokens"/> written for the provider's longer lifetime.</param>
/// <param name="ReasoningTokens">The part of <paramref name="OutputTokens"/> that was reasoning.</param>
internal sealed record ModelResponse(
    AssistantMessage Message,
    StopReason Stop,
    int InputTokens,
    int OutputTokens,
    Error? Error,
    int CachedInputTokens = 0,
    int CacheWriteTokens = 0,
    int CacheWriteLongTokens = 0,
    int ReasoningTokens = 0)
{
    /// <summary>A picture is a visible answer even when the response has no text blocks.</summary>
    public bool HasImage { get; init; }

    /// <summary>True for an empty or thinking-only normal stop, never for a refusal, a picture or a tool call.</summary>
    public bool EmptyEnd => Stop == StopReason.EndTurn && !HasImage
        && Message.Blocks.All(static block => block is ThinkingBlock || block is TextBlock text && string.IsNullOrWhiteSpace(text.Text));

    /// <summary>The tool calls of the answer, in order.</summary>
    public IEnumerable<ToolCallBlock> ToolCalls => Message.Blocks.OfType<ToolCallBlock>();

    /// <summary>
    /// The cached input as it is journaled (plan revision 65, C5): only a part of the input, 1 or more; a report outside
    /// that is not kept, since it is accounting only (AS-19).
    /// </summary>
    public int? CachedInputRecorded => CachedInputTokens > 0 && CachedInputTokens <= InputTokens ? CachedInputTokens : null;

    /// <summary>The digest of the body the provider's adapter sent, as it reported it first in the response (audit 2026-12-02, V15); null when it did not.</summary>
    public Domain.Primitives.Sha256Digest? RequestBody { get; init; }
}
