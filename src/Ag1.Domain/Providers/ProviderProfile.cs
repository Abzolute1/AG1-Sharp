using System.Globalization;

namespace Ag1.Domain.Providers;

/// <summary>
/// How to reach one model (design spec P5.4 contract 2; plan revision 61, design notes C1).
/// A profile states the wire protocol, the base URL, the model and its limits, the key by reference, and the two waits.
/// <see cref="Check"/> names the first thing wrong with it; whether a local profile resolves only to loopback is checked
/// where it is resolved.
/// </summary>
/// <param name="Id">The profile's id: 1 to 64 lower-case letters, digits, <c>.</c>, <c>-</c> or <c>_</c>.</param>
/// <param name="Protocol">The wire protocol.</param>
/// <param name="BaseUrl">The base URL: <c>https</c> on port 443 for a remote profile, <c>http</c> or <c>https</c> for a local one.</param>
/// <param name="Model">The model's name, 1 to 128 printable ASCII characters.</param>
/// <param name="ContextWindow">The model's context window in tokens.</param>
/// <param name="MaxOutputTokens">The most tokens one answer may have.</param>
/// <param name="Effort">The effort the provider is asked for, when it takes one.</param>
/// <param name="SecretRef">The vault reference of the key, when the provider needs one.</param>
/// <param name="Local">Whether the model runs on this machine, reached on loopback only.</param>
/// <param name="MaxTokensField">The name the request gives the output limit.</param>
/// <param name="PrefillTimeoutMs">The longest wait for the first byte; null for the default.</param>
/// <param name="IdleTimeoutMs">The longest wait between two bytes; null for the default.</param>
/// <param name="RefusalFallback">Whether a refusal may fall back on the provider's side.</param>
/// <param name="Private">
/// Whether the model runs on the owner's own network, such as a box on the LAN or a tailnet (audit 2026-12-02, P1): reached on
/// private or loopback addresses only, by <c>http</c> or <c>https</c> on any port. Only a profile the owner stored can be private
/// or local, and the Host's egress checks that, whatever a request says. A profile is local or private, never both.
/// </param>
/// <param name="TurnScopedTails">
/// Anthropic only, off by default (audit 2026-12-02, V1): the harness's states go as turn-scoped system messages that the API clears at
/// the next user message (beta <c>mid-conversation-system-clear-at-2026-08-21</c>), each whole, instead of text blocks of the user turn
/// they were sent in, later ones carrying only what changed. Such a message has the system prompt's authority, which a state's lines,
/// some written by the model or a tool, should not have unasked; and nothing here has been checked against the live API.
/// </param>
/// <param name="Reasoning">
/// How the model's reasoning goes on the wire, from the shipped catalog (provider setup of 2026-12-03); null for the protocol's
/// own behaviour, as before the catalog.
/// </param>
/// <param name="ChatPath">
/// The path of Chat Completions under the base URL, such as <c>/chat/completions</c> for a base URL that already ends in
/// <c>/v1</c>; null for <c>/v1/chat/completions</c>.
/// </param>
/// <param name="OutputCeiling">
/// The highest output limit a session of the profile is given, where the Host knows its model wants longer answers than the usual
/// 32,768 tokens: a local Qwen 4 (row D-P8-105). Never stored: the Host sets it on the profile it builds for the served model. Null for
/// the usual ceiling.
/// </param>
public sealed record ProviderProfile(
    string Id,
    ProviderProtocol Protocol,
    Uri BaseUrl,
    string Model,
    int ContextWindow,
    int MaxOutputTokens,
    string? Effort = null,
    string? SecretRef = null,
    bool Local = false,
    MaxTokensField MaxTokensField = MaxTokensField.MaxTokens,
    int? PrefillTimeoutMs = null,
    int? IdleTimeoutMs = null,
    RefusalFallback RefusalFallback = RefusalFallback.Default,
    bool Private = false,
    bool TurnScopedTails = false,
    ReasoningWire? Reasoning = null,
    string? ChatPath = null,
    int? OutputCeiling = null)
{
    /// <summary>The path of Chat Completions when the profile names none.</summary>
    public const string DefaultChatPath = "/v1/chat/completions";

    /// <summary>The prefill wait of a remote profile, and of a local one, when the profile names none.</summary>
    public const int RemotePrefillTimeoutMs = 120_000, LocalPrefillTimeoutMs = 600_000;

    /// <summary>The idle wait when the profile names none.</summary>
    public const int DefaultIdleTimeoutMs = 60_000;

    /// <summary>The smallest and the largest context window a profile may state.</summary>
    public const int MinContextWindow = 1_024, MaxContextWindow = 10_000_000;

    /// <summary>The local profile of contract 7: an OpenAI-compatible server on this machine, no key.</summary>
    public static ProviderProfile LocalDefault { get; } =
        new("local", ProviderProtocol.OpenAiCompat, new Uri("http://127.0.0.1:8080"), "local", 200_000, 32_768, Local: true);

    /// <summary>
    /// The Anthropic profile of contract 5: the default model with its window and output limit as the vendor's reference
    /// gives them, its key under the vault reference <c>anthropic</c> (plan revision 62, C7).
    /// </summary>
    public static ProviderProfile AnthropicDefault { get; } =
        new("anthropic", ProviderProtocol.Anthropic, new Uri("https://api.anthropic.com"), "claude-opus-5-5", 1_000_000, 128_000, SecretRef: "anthropic");

    /// <summary>Whether the model runs on a server the owner runs: on this machine or on the owner's own network.</summary>
    public bool SelfHosted => Local || Private;

    /// <summary>
    /// The smallest window from which a self-hosted model is sent every harness state where it stood (see <see cref="KeepsHarnessStates"/>):
    /// 65,536 tokens (review of 2026-12-11). On the prompt-prefix bench's 120-request goal the kept states paid for themselves from 64k up
    /// (uncached share 9.3 % against 16.3 % at 64k, 5.8 % against 12.2 % at 131k, on Strata's checkpoints) and not at 32k, where they took
    /// room that history needed: rewrites every 2.4 requests instead of every 4, an exact-prefix uncached share of 32.3 % against 26.0 %.
    /// A smaller window keeps the harness it had: only the live state is sent.
    /// </summary>
    public const int KeepsStatesFromWindow = 65_536;

    /// <summary>
    /// Whether every harness state is sent where it stood, the first of a user's turn whole and each later one as what changed, so that each
    /// request extends the one before (the prompt-cache finding of 2026-12-11): to a self-hosted model whose window is at least
    /// <see cref="KeepsStatesFromWindow"/>. One rule for the wire that writes the request and the counts that plan it.
    /// </summary>
    public bool KeepsHarnessStates => SelfHosted && ContextWindow >= KeepsStatesFromWindow;

    /// <summary>The prefill wait in force: a self-hosted server may load the model first.</summary>
    public int EffectivePrefillTimeoutMs => PrefillTimeoutMs ?? (SelfHosted ? LocalPrefillTimeoutMs : RemotePrefillTimeoutMs);

    /// <summary>The idle wait in force.</summary>
    public int EffectiveIdleTimeoutMs => IdleTimeoutMs ?? DefaultIdleTimeoutMs;

    /// <summary>The origin of <see cref="BaseUrl"/>: scheme, host and port, as requests to it are judged; a URI keeps scheme and host in lower case.</summary>
    public string Origin => BaseUrl.GetLeftPart(UriPartial.Authority);

    /// <summary>The first thing wrong with the profile, or null when there is none.</summary>
    public string? Check()
    {
        if (!IsName(Id, 64))
        {
            return "its id is 1 to 64 lower-case letters, digits, '.', '-' or '_'";
        }

        if (Protocol == ProviderProtocol.None || !Enum.IsDefined(Protocol) || !Enum.IsDefined(MaxTokensField) || !Enum.IsDefined(RefusalFallback))
        {
            return "its protocol, max-tokens field or refusal fallback is not one of those defined";
        }

        if (Address() is { } address)
        {
            return address;
        }

        if (Model.Length is 0 or > 128 || Model.Any(static c => c is < '!' or > '~'))
        {
            return "its model is 1 to 128 printable ASCII characters without spaces";
        }

        if (ContextWindow is < MinContextWindow or > MaxContextWindow)
        {
            return string.Create(CultureInfo.InvariantCulture, $"its context window is {MinContextWindow} to {MaxContextWindow} tokens");
        }

        if (MaxOutputTokens < 1 || MaxOutputTokens >= ContextWindow)
        {
            return "its output limit is at least 1 and below its context window";
        }

        if (Effort is { } effort && (effort.Length is 0 or > 16 || !effort.All(char.IsAsciiLetterLower)))
        {
            return "its effort is 1 to 16 lower-case letters";
        }

        if (SecretRef is { } secret && !IsName(secret, 128))
        {
            return "its secret reference is 1 to 128 lower-case letters, digits, '.', '-' or '_'";
        }

        if (PrefillTimeoutMs is < 1_000 or > 1_800_000)
        {
            return "its prefill wait is 1 s to 30 min";
        }

        if (ChatPath is { } chat && (chat.Length is < 2 or > 64 || chat[0] != '/' || chat.Contains("//", StringComparison.Ordinal) || !chat.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '/' or '.' or '-' or '_')))
        {
            return "its chat path is '/' then up to 63 lower-case letters, digits, '/', '.', '-' or '_'";
        }

        if (Reasoning?.Check() is { } reasoning)
        {
            return reasoning;
        }

        return IdleTimeoutMs is < 1_000 or > 600_000 ? "its idle wait is 1 s to 10 min" : null;
    }

    private string? Address()
    {
        if (!BaseUrl.IsAbsoluteUri || BaseUrl.UserInfo.Length > 0 || BaseUrl.Query.Length > 0 || BaseUrl.Fragment.Length > 0)
        {
            return "its base URL is absolute, with no user information, query or fragment";
        }

        if (Local && Private)
        {
            return "a profile is local (this machine) or private (the owner's network), not both";
        }

        bool https = string.Equals(BaseUrl.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal);
        if (SelfHosted)
        {
            return https || string.Equals(BaseUrl.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal) ? null : "a local or private profile's base URL is http or https";
        }

        return https && BaseUrl.Port == 443 ? null : "a remote profile's base URL is https on port 443";
    }

    private static bool IsName(string text, int max) =>
        text.Length > 0 && text.Length <= max && text.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_');
}
