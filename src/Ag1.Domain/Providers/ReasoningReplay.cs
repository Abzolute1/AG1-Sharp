namespace Ag1.Domain.Providers;

/// <summary>What of an earlier answer's reasoning a chat-compatible request must carry back (provider setup of 2026-12-03).</summary>
public enum ReasoningReplay
{
    /// <summary>Nothing: reasoning is never sent back.</summary>
    None = 0,

    /// <summary>
    /// Each earlier answer's reasoning as its <c>reasoning_content</c>, whenever the request offers tools: the provider refuses a
    /// request with tools whose history lacks it (DeepSeek, as documented).
    /// </summary>
    ReasoningContentWithTools,
}
