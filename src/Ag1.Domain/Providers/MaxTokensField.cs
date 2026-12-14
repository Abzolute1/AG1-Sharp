namespace Ag1.Domain.Providers;

/// <summary>The name an OpenAI-compatible request gives its output limit.</summary>
public enum MaxTokensField
{
    /// <summary><c>max_tokens</c>.</summary>
    MaxTokens = 0,

    /// <summary><c>max_completion_tokens</c>.</summary>
    MaxCompletionTokens,
}
