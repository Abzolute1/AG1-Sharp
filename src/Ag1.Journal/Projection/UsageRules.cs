using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The projection rule of the cost meter (journal schema 11; 2026-12-03): each provider call must belong to the right stage of its
/// conversation request. Its usage adds to the sums of its day, session, provider, model and currency in <c>usage_days</c>, counted toward the
/// session at the top of its line of parents, so that a subagent's requests count toward the session that started it and are also
/// seen on their own.
/// </summary>
internal static class UsageRules
{
    /// <summary>The most parents a session's line is followed through; a deeper line counts toward the last one reached.</summary>
    private const int MaxDepth = 16;

    public static void Record(ModelUsageRecorded usage, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (usage.Check() is { } problem)
        {
            throw Reject.InvalidPayload($"The record of a model request's usage is malformed: {problem}.");
        }

        if (usage.Source == ModelUsageSource.Summary)
        {
            // Compaction can run even before the first conversation request leaves.
            TurnRules.LoadCompiling(usage.TurnId, usage.Request, session, tables);
        }
        else if (usage.Source == ModelUsageSource.Interrupted)
        {
            TurnRules.RequireSent(usage.TurnId, usage.Request, session, tables);
        }
        else if (tables.Turns.Find(usage.TurnId) is not { } turn || turn.SessionId != session.SessionId || turn.Requests < usage.Request)
        {
            throw Reject.Precondition($"Turn {usage.TurnId} of session {session.SessionId} has no answered request {usage.Request} to count.");
        }

        bool priced = usage.CostPicos is not null && !usage.Free;
        tables.Usage.Add(new UsageDayRow(
            usage.Day,
            session.SessionId,
            RootOf(session, tables),
            usage.Provider,
            usage.Model,
            usage.Currency ?? string.Empty,
            Requests: 1,
            usage.FreshInput,
            usage.CacheRead,
            usage.CacheWrite,
            usage.Output,
            usage.Reasoning,
            usage.CostPicos ?? 0,
            PricedRequests: priced ? 1 : 0,
            FreeRequests: usage.Free ? 1 : 0,
            AtMostRequests: priced && usage.AtMost ? 1 : 0,
            context.OccurredUtc));
    }

    /// <summary>The session at the top of <paramref name="session"/>'s line of parents.</summary>
    private static SessionId RootOf(SessionRow session, JournalTables tables)
    {
        SessionRow top = session;
        for (int depth = 0; depth < MaxDepth && top.ParentSessionId is { } parent && tables.Sessions.Find(parent) is { } found; depth++)
        {
            top = found;
        }

        return top.SessionId;
    }
}
