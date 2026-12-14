namespace Ag1.Domain.Providers;

/// <summary>The wire protocol of a profile (design spec P5.4 contract 2).</summary>
public enum ProviderProtocol
{
    /// <summary>Never a protocol; the value of an unset field.</summary>
    None = 0,

    /// <summary>The Anthropic Messages API (contract 5).</summary>
    Anthropic,

    /// <summary>OpenAI-compatible Chat Completions (contract 6), the local profile among them.</summary>
    OpenAiCompat,

    /// <summary>
    /// OpenAI's Responses API (native adapters of 2026-12-03): reasoning levels, function calls and the encrypted reasoning items carried
    /// between stateless requests. Never live-verified.
    /// </summary>
    OpenAiResponses,

    /// <summary>Google's Gemini API, <c>streamGenerateContent</c> (native adapters of 2026-12-03): thinking levels and thought signatures. Never live-verified.</summary>
    Gemini,
}
