using Ag1.Domain.Ids;
using Ag1.Domain.Providers.Pricing;

namespace Ag1.Contracts.Events;

/// <summary>Why the provider was called. Several calls can belong to one conversation request.</summary>
public enum ModelUsageSource
{
    /// <summary>The answer recorded in the conversation, also the default for older usage records.</summary>
    Answer,

    /// <summary>A summary used to make room before compiling the next request.</summary>
    Summary,

    /// <summary>An attempt that reported usage but did not deliver a complete answer.</summary>
    Interrupted,

    /// <summary>Suggested replies requested after a conversation answer.</summary>
    Decision,
}

/// <summary>
/// What one model request used and cost (cost meter of 2026-12-03; journal schema 11), including work outside the transcript.
/// A conversation answer is recorded with its <see cref="TurnModelResponded"/>. The tokens are each counted once; the rates the request was priced at are kept with
/// it, so that a later change of price rewrites nothing. A request of a model whose price is not known has tokens and no cost: never a
/// cost of nothing.
/// </summary>
/// <param name="TurnId">The turn.</param>
/// <param name="Request">The conversation request this call belongs to. A summary precedes the request it prepares.</param>
/// <param name="Provider">The provider's id in the catalog (<c>anthropic</c>, <c>openai</c>, ...), or the profile's id when the catalog knows none.</param>
/// <param name="Model">The model's id at the provider.</param>
/// <param name="Day">The calendar day on this computer when the request ended, <c>yyyy-MM-dd</c>: the day it is counted on.</param>
/// <param name="FreshInput">Input tokens neither read from nor written to the provider's cache.</param>
/// <param name="CacheRead">Input tokens read from the cache.</param>
/// <param name="CacheWrite">Input tokens written to the cache, for either lifetime.</param>
/// <param name="CacheWriteLong">The part of <paramref name="CacheWrite"/> written for the longer lifetime.</param>
/// <param name="Output">Output tokens, reasoning included.</param>
/// <param name="Reasoning">The part of <paramref name="Output"/> that was reasoning.</param>
/// <param name="Currency">The currency of the cost; null when the price is not known or the model is free.</param>
/// <param name="Rates">The rates applied, in millionths of the currency per million tokens; null when the price is not known.</param>
/// <param name="CostPicos">The cost in millionths of a millionth of the currency; null when the price is not known.</param>
/// <param name="AtMost">Whether <paramref name="CostPicos"/> is an upper bound rather than exact.</param>
/// <param name="Free">Whether the model costs nothing: one on the owner's own server.</param>
public sealed record ModelUsageRecorded(
    TurnId TurnId,
    int Request,
    string Provider,
    string Model,
    string Day,
    long FreshInput,
    long CacheRead,
    long CacheWrite,
    long CacheWriteLong,
    long Output,
    long Reasoning,
    string? Currency = null,
    TokenRates? Rates = null,
    long? CostPicos = null,
    bool AtMost = false,
    bool Free = false) : EventPayload
{
    /// <summary>The longest provider or model id.</summary>
    public const int MaxIdLength = 128;

    /// <summary>The call that incurred this usage. Preserve the original bytes for ordinary answers.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ModelUsageSource Source { get; init; }

    /// <summary>The first thing wrong with the record, or null.</summary>
    public string? Check()
    {
        if (!Enum.IsDefined(Source))
        {
            return "the source of the usage is unknown";
        }

        if (Request < 1 || Provider.Length is 0 or > MaxIdLength || Model.Length is 0 or > MaxIdLength || !DateOnly.TryParseExact(Day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
        {
            return "its request, provider, model or day is not one";
        }

        if (FreshInput < 0 || CacheRead < 0 || CacheWrite < 0 || CacheWriteLong < 0 || CacheWriteLong > CacheWrite || Output < 0 || Reasoning < 0 || Reasoning > Output)
        {
            return "a token count is negative or larger than its whole";
        }

        if (Free)
        {
            return CostPicos == 0 && Currency is null && !AtMost ? null : "a free request costs nothing, in no currency";
        }

        bool priced = CostPicos is not null;
        if (priced != (Currency is not null) || priced != (Rates is not null) || (!priced && AtMost))
        {
            return "a cost comes with its currency and rates, or none of them does";
        }

        return CostPicos is < 0 || (Currency is { } currency && (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))) || Rates?.Check() is not null
            ? "its cost, currency or rates are not valid"
            : null;
    }
}
