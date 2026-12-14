using Ag1.Domain.Ids;

namespace Ag1.Journal.Rows;

/// <summary>
/// What the model requests of one session used and cost on one day, with one provider, model and currency (journal schema 11; the
/// cost meter of 2026-12-03). A request whose price is not known adds its tokens and no cost: <see cref="Unpriced"/> counts them.
/// </summary>
/// <param name="Day">The calendar day on the computer that made the requests, <c>yyyy-MM-dd</c>.</param>
/// <param name="SessionId">The session that made them: a subagent's own session for its requests.</param>
/// <param name="RootSessionId">The session they count toward: the top of <see cref="SessionId"/>'s line of parents, or itself.</param>
/// <param name="Provider">The provider's id.</param>
/// <param name="Model">The model's id.</param>
/// <param name="Currency">The currency of the cost; empty when no request of the row had a known price.</param>
/// <param name="Requests">How many requests.</param>
/// <param name="FreshInput">Their input tokens neither read from nor written to the cache.</param>
/// <param name="CacheRead">Their input tokens read from the cache.</param>
/// <param name="CacheWrite">Their input tokens written to the cache.</param>
/// <param name="Output">Their output tokens, reasoning included.</param>
/// <param name="Reasoning">The part of <paramref name="Output"/> that was reasoning.</param>
/// <param name="CostPicos">What the priced ones cost, in millionths of a millionth of the currency.</param>
/// <param name="PricedRequests">How many had a known price and cost something or nothing.</param>
/// <param name="FreeRequests">How many went to a model that costs nothing.</param>
/// <param name="AtMostRequests">How many of the priced ones cost at most their figure rather than exactly it.</param>
/// <param name="LastUtc">When the last of them was recorded.</param>
public sealed record UsageDayRow(
    string Day,
    SessionId SessionId,
    SessionId RootSessionId,
    string Provider,
    string Model,
    string Currency,
    long Requests,
    long FreshInput,
    long CacheRead,
    long CacheWrite,
    long Output,
    long Reasoning,
    long CostPicos,
    long PricedRequests,
    long FreeRequests,
    long AtMostRequests,
    DateTimeOffset LastUtc)
{
    /// <summary>How many requests had no known price: their tokens are counted, their cost is not.</summary>
    public long Unpriced => Requests - PricedRequests - FreeRequests;
}
