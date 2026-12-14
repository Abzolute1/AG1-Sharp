namespace Ag1.Host.Providers;

/// <summary>One profile as the store writes it; <see cref="ProfileCodec"/> checks it with the profile's own checks.</summary>
/// <param name="Id">The id.</param>
/// <param name="Protocol"><c>anthropic</c> or <c>openAiCompat</c>.</param>
/// <param name="BaseUrl">The base URL.</param>
/// <param name="Model">The model's id at the endpoint.</param>
/// <param name="ContextWindow">The window in tokens.</param>
/// <param name="MaxOutputTokens">The output limit in tokens.</param>
/// <param name="Network"><c>public</c> (the default), <c>local</c> or <c>private</c>.</param>
/// <param name="SecretRef">The vault name of the key; null for none.</param>
/// <param name="Effort">The effort asked for when a session names none; null for <c>high</c>.</param>
/// <param name="MaxTokensField"><c>max_tokens</c> (the default) or <c>max_completion_tokens</c>.</param>
/// <param name="PrefillTimeoutMs">The longest wait for the first byte; null for the default.</param>
/// <param name="IdleTimeoutMs">The longest wait between two bytes; null for the default.</param>
/// <param name="RefusalFallback">For Anthropic: whether a refusal may fall back on the provider's side; null for yes.</param>
internal sealed record ProfileEntry(
    string Id,
    string Protocol,
    string BaseUrl,
    string Model,
    int ContextWindow,
    int MaxOutputTokens,
    string? Network = null,
    string? SecretRef = null,
    string? Effort = null,
    string? MaxTokensField = null,
    int? PrefillTimeoutMs = null,
    int? IdleTimeoutMs = null,
    bool? RefusalFallback = null);
