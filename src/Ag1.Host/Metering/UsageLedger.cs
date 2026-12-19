using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Journal;
using Ag1.Journal.Rows;

namespace Ag1.Host.Metering;

/// <summary>
/// The cost meter of the Host (2026-12-03): what the journal counted, read per session, day and model, and the owner's spend limits,
/// asked before every model request. Only requests with a known price count toward a limit; a model with no known price is counted in
/// tokens alone. A reached limit pauses further requests unless the model is known to be free.
/// </summary>
internal sealed class UsageLedger(IUsageRows reader, UsageLimitStore limits, TimeProvider time) : ISpendCoordinator
{
    private readonly SpendReservations _reservations = new();

    /// <summary>A meter over the Host's journal.</summary>
    public UsageLedger(JournalReader journal, UsageLimitStore limits, TimeProvider time)
        : this(new JournalUsageRows(journal), limits, time)
    {
    }

    /// <summary>The first and last days there can be.</summary>
    public const string FirstDay = "0001-01-01", LastDay = "9999-12-31";

    /// <summary>The most parents a session's line is followed through, as the journal's own rule does.</summary>
    private const int MaxDepth = 16;

    /// <summary>The names a person reads for each model's figures; the shipped catalog's when none is given.</summary>
    public UsageNames? Names { get; init; }

    /// <summary>The owner's limits.</summary>
    public UsageLimitStore Limits => limits;

    /// <summary>Today on this computer, <c>yyyy-MM-dd</c>.</summary>
    public string Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).DateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public async ValueTask<string?> RefusalAsync(SessionId session, CancellationToken cancellationToken) =>
        (await RemainingAsync(session, cancellationToken).ConfigureAwait(false)).Refusal;

    /// <inheritdoc />
    public ValueTask<IDisposable?> AdmitAsync(SessionId session, long ceilingPicos, Func<Task, CancellationToken, Task>? waitForRoom, CancellationToken cancellationToken) =>
        _reservations.EnterAsync(ceilingPicos, token => RemainingAsync(session, token), waitForRoom, cancellationToken);

    private async ValueTask<RemainingSpend> RemainingAsync(SessionId session, CancellationToken cancellationToken)
    {
        UsageLimitsFile set;
        try
        {
            set = limits.Read();
        }
        catch (Ag1Exception invalid) when (invalid.Code == ErrorCodes.SpendLimitsUnsaved)
        {
            return new RemainingSpend(Refusal: invalid.Message);
        }

        var left = new RemainingSpend();
        if (set.SessionPicos is { } perSession)
        {
            SessionId root = await RootAsync(session, cancellationToken).ConfigureAwait(false);
            long spent = UsageReport.Spent(await reader.ListAsync(root, FirstDay, LastDay, cancellationToken).ConfigureAwait(false), set.Currency);
            if (spent >= perSession)
            {
                return new RemainingSpend(Refusal: $"This session has spent {UsageMoney.Shown(spent, set.Currency)}, which reaches its spend limit of {UsageMoney.Shown(perSession, set.Currency)} per session, so the next request to the model was not sent. "
                    + "To go on, raise or remove the limit under Settings, Usage and cost, or with: ag1s usage limit --session <amount> (or --no-session-limit).");
            }

            left = new RemainingSpend(root, perSession - spent);
        }

        if (set.DayPicos is { } perDay)
        {
            string today = Today;
            long spent = UsageReport.Spent(await reader.ListAsync(null, today, today, cancellationToken).ConfigureAwait(false), set.Currency);
            if (spent >= perDay)
            {
                return new RemainingSpend(Refusal: $"Today's requests have cost {UsageMoney.Shown(spent, set.Currency)}, which reaches the daily spend limit of {UsageMoney.Shown(perDay, set.Currency)}, so the next request to the model was not sent. "
                    + "To go on today, raise or remove the limit under Settings, Usage and cost, or with: ag1s usage limit --day <amount> (or --no-day-limit).");
            }

            left = left with { Day = perDay - spent };
        }

        return left;
    }

    /// <summary>What <c>usage.read</c> answers.</summary>
    /// <exception cref="MalformedValueException">A day is not <c>yyyy-MM-dd</c>, or the first comes after the last.</exception>
    /// <exception cref="Ag1Exception">The session does not exist.</exception>
    public async Task<UsageBody> ReadAsync(UsageReadBody request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string from = Day(request.Since, "first") ?? FirstDay;
        string until = Day(request.Until, "last") ?? LastDay;
        if (string.CompareOrdinal(from, until) > 0)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, "The first day counted comes after the last.");
        }

        IReadOnlyList<UsageDayRow> rows;
        if (request.SessionId is { } session)
        {
            if (!(await reader.FindAsync(session, cancellationToken).ConfigureAwait(false)).Exists)
            {
                throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {session} does not exist.");
            }

            SessionId root = await RootAsync(session, cancellationToken).ConfigureAwait(false);
            rows = await reader.ListAsync(root, from, until, cancellationToken).ConfigureAwait(false);

            // A subagent's own session: its requests only; its parent's total holds them too.
            rows = root == session ? rows : [.. rows.Where(row => row.SessionId == session)];
        }
        else
        {
            rows = await reader.ListAsync(null, from, until, cancellationToken).ConfigureAwait(false);
        }

        string since = request.Since ?? (rows.Count > 0 ? rows.Min(static row => row.Day)! : Today);
        return UsageReport.Of(rows, since, request.Until ?? Today, await LimitsAsync(cancellationToken).ConfigureAwait(false), Names);
    }

    /// <summary>What <c>usage.limit.read</c> answers: the limits, and what today has cost so far.</summary>
    public async Task<UsageLimitsBody> LimitsAsync(CancellationToken cancellationToken)
    {
        UsageLimitsFile set = limits.Read();
        string today = Today;
        IReadOnlyList<UsageDayRow> rows = await reader.ListAsync(null, today, today, cancellationToken).ConfigureAwait(false);
        return new UsageLimitsBody(
            set.Currency,
            UsageReport.Cost(set.Currency, UsageReport.Spent(rows, set.Currency)),
            rows.Sum(static row => row.Unpriced),
            set.SessionPicos is { } session ? UsageMoney.Amount(session) : null,
            set.DayPicos is { } day ? UsageMoney.Amount(day) : null);
    }

    /// <summary>What <c>usage.limit.set</c> answers, once the limits are saved.</summary>
    /// <exception cref="MalformedValueException">A limit is not an amount above 0 with at most two decimals.</exception>
    /// <exception cref="Ag1Exception">The limits could not be saved.</exception>
    public Task<UsageLimitsBody> SetLimitsAsync(UsageLimitSetBody request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        long? session = request.Session is { } perSession ? UsageMoney.Limit(perSession, "session") : null;
        long? day = request.Day is { } perDay ? UsageMoney.Limit(perDay, "daily") : null;
        limits.Set(session, day);
        _reservations.LimitsChanged();
        return LimitsAsync(cancellationToken);
    }

    /// <summary>The session at the top of <paramref name="session"/>'s line of parents, as the journal counts it.</summary>
    private async Task<SessionId> RootAsync(SessionId session, CancellationToken cancellationToken)
    {
        SessionId top = session;
        for (int depth = 0; depth < MaxDepth; depth++)
        {
            if ((await reader.FindAsync(top, cancellationToken).ConfigureAwait(false)).Parent is not { } parent
                || !(await reader.FindAsync(parent, cancellationToken).ConfigureAwait(false)).Exists)
            {
                break;
            }

            top = parent;
        }

        return top;
    }

    private static string? Day(string? text, string which) =>
        text is null ? null
        : DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? text
        : throw new MalformedValueException(ErrorCodes.TextMalformed, $"The {which} day counted is a date written yyyy-MM-dd, such as 2026-12-03.");
}
