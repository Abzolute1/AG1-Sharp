namespace Ag1.Domain.Providers.Pricing;

/// <summary>
/// The rates of a request whose prompt is long (cost meter of 2026-12-03): when every input token of the request together, cached or
/// not, is above <paramref name="PromptAbove"/>, every token of the request is priced at <paramref name="Rates"/>, as Anthropic, OpenAI,
/// Google and xAI document it.
/// </summary>
/// <param name="PromptAbove">The prompt size, in tokens, above which these rates apply.</param>
/// <param name="Rates">The rates.</param>
public sealed record PriceTier(long PromptAbove, TokenRates Rates);
