using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

// The cost meter's messages (2026-12-03): usage.read, usage.limit.read, usage.limit.set and the usage.changed event. Days are the
// computer's calendar days, yyyy-MM-dd. A cost is given exactly, as a decimal string in the currency (amount), and as whole
// millionths of a millionth of it (picos), so that a client sums without rounding.

/// <summary><c>usage.read</c>: what the model requests used and cost.</summary>
/// <param name="SessionId">A session: its own requests and its subagents'; absent for every session.</param>
/// <param name="Since">The first day counted, <c>yyyy-MM-dd</c>; absent for the first there is.</param>
/// <param name="Until">The last day counted, <c>yyyy-MM-dd</c>; absent for today and after.</param>
public sealed record UsageReadBody(SessionId? SessionId = null, string? Since = null, string? Until = null);

/// <summary>An exact cost in one currency.</summary>
/// <param name="Currency">The ISO 4217 code, such as <c>USD</c>.</param>
/// <param name="Amount">The cost as an exact decimal, such as <c>0.004213</c>.</param>
/// <param name="Picos">The cost in millionths of a millionth of the currency.</param>
public sealed record UsageCostBody(string Currency, string Amount, long Picos);

/// <summary>
/// What some requests used and cost. <paramref name="Costs"/> holds the cost of those with a known price, one entry per currency;
/// <paramref name="Unpriced"/> counts those whose model has no known price, whose tokens are counted and cost is not: a client shows
/// "tokens only" for them, never a cost of nothing.
/// </summary>
/// <param name="Requests">How many requests.</param>
/// <param name="FreshInput">Input tokens neither read from nor written to a cache.</param>
/// <param name="CacheRead">Input tokens read from a cache.</param>
/// <param name="CacheWrite">Input tokens written to a cache.</param>
/// <param name="Output">Output tokens, reasoning included.</param>
/// <param name="Reasoning">The part of <paramref name="Output"/> that was reasoning.</param>
/// <param name="Costs">The cost of the priced requests, per currency; empty when none was priced.</param>
/// <param name="Unpriced">How many requests had no known price.</param>
/// <param name="Free">How many went to a model that costs nothing (one on the owner's own server).</param>
/// <param name="AtMost">Whether a cost is an upper bound rather than exact: some request was priced at a peak rate the provider may not have charged.</param>
public sealed record UsageTotalBody(
    long Requests,
    long FreshInput,
    long CacheRead,
    long CacheWrite,
    long Output,
    long Reasoning,
    IReadOnlyList<UsageCostBody> Costs,
    long Unpriced,
    long Free,
    bool AtMost);

/// <summary>A subagent's own usage, which its parent session's total includes.</summary>
/// <param name="SessionId">The subagent's session.</param>
/// <param name="Total">What its requests used and cost.</param>
public sealed record UsageSubagentBody(SessionId SessionId, UsageTotalBody Total);

/// <summary>One session's usage: its own requests, its subagents', and both together.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Total">Its requests and its subagents' together.</param>
/// <param name="Own">Its own requests.</param>
/// <param name="Subagents">Each subagent's, in the order of their sessions.</param>
public sealed record UsageSessionBody(SessionId SessionId, UsageTotalBody Total, UsageTotalBody Own, IReadOnlyList<UsageSubagentBody> Subagents);

/// <summary>One day's usage.</summary>
/// <param name="Day">The day, <c>yyyy-MM-dd</c>.</param>
/// <param name="Total">What the day's requests used and cost.</param>
public sealed record UsageDayBody(string Day, UsageTotalBody Total);

/// <summary>One model's usage.</summary>
/// <param name="Provider">The provider's id, such as <c>anthropic</c>.</param>
/// <param name="Model">The model's id.</param>
/// <param name="Total">What its requests used and cost.</param>
/// <param name="ModelName">The model's name for a person: the catalog's, else its id (2026-12-03); absent from an older Host.</param>
/// <param name="ProviderName">The provider's name for a person, such as <c>Anthropic</c> (2026-12-03); absent from an older Host.</param>
public sealed record UsageModelBody(string Provider, string Model, UsageTotalBody Total, string? ModelName = null, string? ProviderName = null);

/// <summary>The answer to <c>usage.read</c>.</summary>
/// <param name="Since">The first day counted.</param>
/// <param name="Until">The last day counted.</param>
/// <param name="Total">Everything counted.</param>
/// <param name="Sessions">Per session, its subagents within it, newest activity first.</param>
/// <param name="Days">Per day, oldest first.</param>
/// <param name="Models">Per model, the costliest first.</param>
/// <param name="Limits">The spend limits and what they count now.</param>
public sealed record UsageBody(
    string Since,
    string Until,
    UsageTotalBody Total,
    IReadOnlyList<UsageSessionBody> Sessions,
    IReadOnlyList<UsageDayBody> Days,
    IReadOnlyList<UsageModelBody> Models,
    UsageLimitsBody Limits);

/// <summary>
/// The owner's spend limits (<c>usage.limit.read</c>, and the answer to <c>usage.limit.set</c>). A request that would start when a
/// session's spending has reached <paramref name="Session"/>, or today's has reached <paramref name="Day"/>, is not sent.
/// </summary>
/// <param name="Currency">The currency of the limits: <c>USD</c>.</param>
/// <param name="Session">The most one session, its subagents included, may spend, as a decimal; absent for no limit.</param>
/// <param name="Day">The most every session together may spend in one day, as a decimal; absent for no limit.</param>
/// <param name="SpentToday">What today's priced requests cost so far, in that currency.</param>
/// <param name="UnpricedToday">How many of today's requests had no known price, and so are not in <paramref name="SpentToday"/>.</param>
public sealed record UsageLimitsBody(string Currency, UsageCostBody SpentToday, long UnpricedToday, string? Session = null, string? Day = null);

/// <summary>
/// <c>usage.limit.set</c>, owner only: the spend limits, each a decimal amount in the currency of the limits with at most two decimals
/// after the point, above 0; absent or null to have no such limit. Both are set at once: a member left out is no limit.
/// </summary>
/// <param name="Session">The most one session, its subagents included, may spend.</param>
/// <param name="Day">The most every session together may spend in one day.</param>
public sealed record UsageLimitSetBody(string? Session = null, string? Day = null);

/// <summary>
/// Event <c>usage.changed</c>: a request of a session was answered and counted. Not durable; the journal holds
/// <c>turn.model_usage</c>. The totals of the session, and of its parent for a subagent, are read again with <c>usage.read</c>.
/// </summary>
/// <param name="SessionId">The session that made the request: a subagent's own session for its requests.</param>
/// <param name="TurnId">Its turn.</param>
/// <param name="Provider">The provider's id.</param>
/// <param name="Model">The model's id.</param>
/// <param name="Request">What the one request used and cost.</param>
/// <param name="ModelName">The model's name for a person: the catalog's, else its id (2026-12-03); absent from an older Host.</param>
/// <param name="ProviderName">The provider's name for a person (2026-12-03); absent from an older Host.</param>
public sealed record UsageChangedBody(SessionId SessionId, TurnId TurnId, string Provider, string Model, UsageTotalBody Request, string? ModelName = null, string? ProviderName = null);
