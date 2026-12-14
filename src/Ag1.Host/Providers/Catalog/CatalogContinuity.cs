namespace Ag1.Host.Providers.Catalog;

/// <summary>What of a model's reasoning must be carried back.</summary>
/// <param name="Replay">
/// <c>signedThinking</c>, <c>reasoningContentWithTools</c>, <c>encryptedReasoning</c>, <c>responseItems</c>, <c>thoughtSignatures</c>
/// or <c>none</c>; only <c>reasoningContentWithTools</c> is done by the chat adapter, the signed thinking by the Anthropic one.
/// </param>
/// <param name="Signed">Whether it is signed.</param>
/// <param name="PrefixBound">Whether a changed prefix invalidates it.</param>
/// <param name="Recovery">How a changed prefix is survived, in words.</param>
internal sealed record CatalogContinuity(string Replay, bool? Signed = null, bool? PrefixBound = null, string? Recovery = null);
