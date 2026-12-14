namespace Ag1.Domain.Providers.Pricing;

/// <summary>What one request cost, and the rates it was priced at, kept with it so that a later change of price rewrites nothing.</summary>
/// <param name="Rates">The rates applied.</param>
/// <param name="CostPicos">The cost in millionths of a millionth of the currency.</param>
/// <param name="AtMost">Whether the cost is an upper bound rather than exact (an <see cref="OffPeakRule"/> the request touched).</param>
public sealed record PriceQuote(TokenRates Rates, long CostPicos, bool AtMost);
