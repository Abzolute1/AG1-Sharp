namespace Ag1.Domain.Providers;

/// <summary>
/// The version of how each provider adapter lays a neutral request out on its wire (audit 2026-12-02, V15). It is part of the
/// configuration key, so that a build whose adapter writes the same history in other bytes rebases once, canonically, instead of
/// sending a prefix the provider's cache and its reasoning binding do not know. An adapter that changes its layout raises its number.
/// </summary>
public static class WireFormat
{
    /// <summary>
    /// The Anthropic layout. 2: the harness states recorded before their answers stand where they were sent, later ones of a turn
    /// with their changed sections only (V1), or turn-scoped system messages under a profile's flag.
    /// </summary>
    public const string Anthropic = "anthropic.2";

    /// <summary>The OpenAI-compatible layout. 2: of the harness states only the live one is sent (V1).</summary>
    public const string OpenAiCompat = "openai-compat.2";

    /// <summary>The OpenAI Responses layout (native adapters of 2026-12-03). 1: of the harness states only the live one is sent.</summary>
    public const string OpenAiResponses = "openai-responses.1";

    /// <summary>The Gemini layout (native adapters of 2026-12-03). 1: of the harness states only the live one is sent.</summary>
    public const string Gemini = "gemini.1";

    /// <summary>
    /// The layout a profile's requests are written in; with <see cref="ProviderProfile.TurnScopedTails"/> the Anthropic one is
    /// another, so turning the flag on or off rebases.
    /// </summary>
    public static string Of(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Protocol switch
        {
            ProviderProtocol.Anthropic => profile.TurnScopedTails ? Anthropic + "+turn-scoped" : Anthropic,
            ProviderProtocol.OpenAiCompat => OpenAiCompat,
            ProviderProtocol.OpenAiResponses => OpenAiResponses,
            ProviderProtocol.Gemini => Gemini,
            _ => "none",
        };
    }
}
