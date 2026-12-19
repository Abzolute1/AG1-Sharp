using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers.Pricing;

namespace Ag1.Kernel.Turns;

/// <summary>
/// The cost meter of a turn (2026-12-03): the owner's spend limits asked before each request, and what each answered request used and
/// cost recorded in the batch of its response. A request whose model has no known price is recorded with its tokens and no cost.
/// </summary>
internal static class UsageMeter
{
    /// <summary>Throws when the owner's spend limits hold the next request of <paramref name="session"/> back; nothing of it has run.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.SpendLimitReached"/>, with the gate's words.</exception>
    public static async Task CheckAsync(KernelPorts ports, KernelOptions options, SessionId session, CancellationToken cancellationToken)
    {
        if (options.Metered?.Price?.Free != true && ports.Spend is { } spend && await spend.RefusalAsync(session, cancellationToken).ConfigureAwait(false) is { } refusal)
        {
            throw new Ag1Exception(ErrorCodes.SpendLimitReached, refusal);
        }
    }

    /// <summary>
    /// The facts of an answered request: <paramref name="responded"/>, and after it what the request used and cost when the session's
    /// options name the model it went to.
    /// </summary>
    public static EventPayload[] Facts(TurnModelResponded responded, ModelResponse response, KernelOptions options, DateTimeOffset started, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(responded);
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        return options.Metered is { } metered ? [responded, Usage(responded, response, metered, started, time)] : [responded];
    }

    /// <summary>Tells <paramref name="observer"/> of the usage among <paramref name="facts"/>, once they are recorded.</summary>
    public static void Tell(ISessionObserver? observer, SessionId session, EventPayload[] facts)
    {
        if (observer is not null && facts.OfType<ModelUsageRecorded>().FirstOrDefault() is { } usage)
        {
            observer.OnUsage(session, usage);
        }
    }

    /// <summary>What the request used, priced at the rates in force when it ran.</summary>
    internal static ModelUsageRecorded Usage(TurnModelResponded responded, ModelResponse response, MeteredModel metered, DateTimeOffset started, TimeProvider time) =>
        Usage(responded.TurnId, responded.Request, response, metered, started, time);

    /// <summary>
    /// What a request of turn <paramref name="turn"/> used, counted under its conversation request <paramref name="request"/>: also a request
    /// the turn's conversation never holds, as the decision card's is (2026-12-10).
    /// </summary>
    internal static ModelUsageRecorded Usage(TurnId turn, int request, ModelResponse response, MeteredModel metered, DateTimeOffset started, TimeProvider time)
    {
        DateTimeOffset ended = time.GetUtcNow();
        UsageTokens tokens = UsageTokens.Of(response.InputTokens, response.CachedInputTokens, response.CacheWriteTokens, response.CacheWriteLongTokens, response.OutputTokens, response.ReasoningTokens);
        string day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ended, time.LocalTimeZone).DateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var usage = new ModelUsageRecorded(
            turn,
            request,
            Bounded(metered.Provider),
            Bounded(metered.Model),
            day,
            tokens.FreshInput,
            tokens.CacheRead,
            tokens.CacheWrite,
            tokens.CacheWriteLong,
            tokens.Output,
            tokens.Reasoning);
        if (metered.Price is not { } price || price.Check() is not null)
        {
            return usage;
        }

        if (price.Free)
        {
            return usage with { CostPicos = 0, Free = true };
        }

        return price.Quote(tokens, started, ended) is { } quote
            ? usage with { Currency = price.Currency, Rates = quote.Rates, CostPicos = quote.CostPicos, AtMost = quote.AtMost }
            : usage;
    }

    /// <summary>An id as the record keeps it: at most <see cref="ModelUsageRecorded.MaxIdLength"/> characters, never empty.</summary>
    private static string Bounded(string id) =>
        id.Length == 0 ? "unknown" : id.Length <= ModelUsageRecorded.MaxIdLength ? id : id[..ModelUsageRecorded.MaxIdLength];
}
