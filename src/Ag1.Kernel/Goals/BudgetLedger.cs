using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;

namespace Ag1.Kernel.Goals;

/// <summary>
/// A goal's budget ledger as its journal events state it (P4.4 contract 11; plan revision 47,
/// design notes 8a; schema 6, D10): every reservation, what it is charged, and the same
/// arithmetic the journal checks with, so the Kernel decides before it asks and the journal only confirms.
/// </summary>
internal sealed class BudgetLedger
{
    /// <summary>The tools whose calls are verification (contract 11): what remains when only the reserve does (F-6).</summary>
    public static readonly IReadOnlySet<string> VerificationTools = new HashSet<string>(StringComparer.Ordinal)
    {
        "check", "complete", "read", "ls", "grep", "find", "repo", "task_state", "todo",
    };

    private readonly Dictionary<ReservationId, Entry> _entries = [];

    public BudgetLedger(GoalBudgets limits) => Limits = limits;

    private enum State
    {
        Held,
        Settled,
        Unresolved,
        Reviewed,
    }

    /// <summary>The goal's limits: those it started with, or the latest a resume gave it (row D-P8-115); its spend is kept either way.</summary>
    public GoalBudgets Limits { get; set; }

    /// <summary>How many reservations are unresolved and not yet reviewed.</summary>
    public int Unresolved => _entries.Values.Count(static entry => entry.State == State.Unresolved);

    /// <summary>The unresolved reservations nobody reviewed, in the order they were made.</summary>
    public IReadOnlyList<BudgetReserved> UnresolvedReservations =>
        [.. _entries.Values.Where(static entry => entry.State == State.Unresolved).OrderBy(static entry => entry.Order).Select(static entry => entry.Reserved)];

    /// <summary>Whether the charged spend has reached a limit of tokens, tool calls or model requests (the journal's <c>Exhausted</c>).</summary>
    public bool Exhausted
    {
        get
        {
            (long tokens, long tools, long requests) = Spent(normalOnly: false);
            return tokens >= Limits.Tokens || tools >= Limits.ToolCalls || requests >= Limits.ModelRequests;
        }
    }

    /// <summary>Whether a phase is one of a goal at work, which reserves its budget (B1).</summary>
    public static bool AtWork(GoalPhase phase) => phase is GoalPhase.Planning or GoalPhase.PlanSubmitted or GoalPhase.Executing or GoalPhase.Verifying or GoalPhase.Committing;

    /// <summary>Whether a phase is one in which the goal stalls: executing or verifying (the journal's <c>CanStall</c>).</summary>
    public static bool CanStall(GoalPhase phase) => phase is GoalPhase.Executing or GoalPhase.Verifying;

    /// <summary>The class a tool call of <paramref name="tool"/> reserves (B4).</summary>
    public static BudgetClass ClassOf(string tool) => VerificationTools.Contains(tool) ? BudgetClass.Verification : BudgetClass.Normal;

    /// <summary>Whether the wall clock, <paramref name="elapsedMs"/> since the goal's start, has reached its limit (the journal's <c>OutOfTime</c>).</summary>
    public bool OutOfTime(long elapsedMs) => elapsedMs >= Limits.WallClockMs;

    /// <summary>
    /// F-6 (contract 11): whether ordinary work has reached its limit minus the reserve on some dimension, its tokens,
    /// its tool calls, its model requests or its time, so that one more unit of ordinary work fits none; the time's
    /// reserve holds from its ceiling on (R4). Found by scenario S6 (plan revision 53): asked of a tool call alone, it
    /// missed ordinary requests or tokens standing exactly at their ceiling.
    /// </summary>
    public bool OnlyVerificationRemains(long elapsedMs) =>
        elapsedMs >= BudgetArithmetic.NormalCeiling(Limits.WallClockMs) || !Fits(BudgetClass.Normal, tokens: 1, tools: 1, requests: 1, elapsedMs);

    /// <summary>
    /// The class a reservation of <paramref name="tokens"/>, <paramref name="tools"/> tool calls and
    /// <paramref name="requests"/> model requests takes: ordinary while that fits under every ceiling, verification
    /// while it fits the limits, otherwise none (B3).
    /// </summary>
    public BudgetClass? ClassFor(long tokens, int tools, int requests, long elapsedMs) =>
        Fits(BudgetClass.Normal, tokens, tools, requests, elapsedMs) ? BudgetClass.Normal
        : Fits(BudgetClass.Verification, tokens, tools, requests, elapsedMs) ? BudgetClass.Verification
        : null;

    /// <summary>Exactly the journal's check of a reservation (D10): no dimension over its limit, and ordinary work not into the reserve.</summary>
    public bool Fits(BudgetClass budgetClass, long tokens, int tools, int requests, long elapsedMs)
    {
        (long allTokens, long allTools, long allRequests) = Spent(normalOnly: false);
        if (allTokens + tokens > Limits.Tokens || allTools + tools > Limits.ToolCalls || allRequests + requests > Limits.ModelRequests || elapsedMs > Limits.WallClockMs)
        {
            return false;
        }

        if (budgetClass != BudgetClass.Normal)
        {
            return true;
        }

        (long normalTokens, long normalTools, long normalRequests) = Spent(normalOnly: true);
        return normalTokens + tokens <= BudgetArithmetic.NormalCeiling(Limits.Tokens)
            && normalTools + tools <= BudgetArithmetic.NormalCeiling(Limits.ToolCalls)
            && normalRequests + requests <= BudgetArithmetic.NormalCeiling(Limits.ModelRequests)
            && elapsedMs <= BudgetArithmetic.NormalCeiling(Limits.WallClockMs);
    }

    /// <summary>What the goal has spent: a settled reservation its reported tokens, any other its reserved ones; every reservation its one call or request.</summary>
    public (long Tokens, long ToolCalls, long ModelRequests) Spent(bool normalOnly)
    {
        IEnumerable<Entry> charged = normalOnly ? _entries.Values.Where(static entry => entry.Reserved.Class == BudgetClass.Normal) : _entries.Values;
        long tokens = 0, tools = 0, requests = 0;
        foreach (Entry entry in charged)
        {
            tokens += entry.State == State.Settled ? entry.SettledTokens : entry.Reserved.Tokens;
            tools += entry.Reserved.Kind == BudgetKind.ToolCall ? 1 : 0;
            requests += entry.Reserved.Kind == BudgetKind.ModelRequest ? 1 : 0;
        }

        return (tokens, tools, requests);
    }

    /// <summary>The held reservation of the tool call <paramref name="operation"/>, if there is one.</summary>
    public ReservationId? HeldFor(OperationId operation) =>
        _entries.Values.FirstOrDefault(entry => entry.State == State.Held && entry.Reserved.OperationId == operation)?.Reserved.ReservationId;

    /// <summary>The held reservation of a model request of <paramref name="turn"/>, if there is one.</summary>
    public ReservationId? HeldFor(TurnId turn) =>
        _entries.Values.FirstOrDefault(entry => entry.State == State.Held && entry.Reserved.Kind == BudgetKind.ModelRequest && entry.Reserved.TurnId == turn)?.Reserved.ReservationId;

    /// <summary>A copy, to follow a batch before it is appended.</summary>
    public BudgetLedger Copy()
    {
        var copy = new BudgetLedger(Limits);
        foreach ((ReservationId id, Entry entry) in _entries)
        {
            copy._entries[id] = new Entry(entry.Reserved, entry.Order) { State = entry.State, SettledTokens = entry.SettledTokens };
        }

        return copy;
    }

    /// <summary>Applies one budget event of the goal; any other is not the ledger's.</summary>
    public void Apply(EventPayload payload)
    {
        switch (payload)
        {
            case BudgetReserved reserved:
                _entries[reserved.ReservationId] = new Entry(reserved, _entries.Count);
                break;
            case BudgetSettled settled when _entries.TryGetValue(settled.ReservationId, out Entry? entry):
                entry.State = State.Settled;
                entry.SettledTokens = settled.Tokens;
                break;
            case BudgetUnresolved unresolved when _entries.TryGetValue(unresolved.ReservationId, out Entry? entry):
                entry.State = State.Unresolved;
                break;
            case BudgetReviewed reviewed:
                foreach (ReservationId id in reviewed.ReservationIds)
                {
                    if (_entries.TryGetValue(id, out Entry? one))
                    {
                        one.State = State.Reviewed;
                    }
                }

                break;
        }
    }

    private sealed class Entry(BudgetReserved reserved, int order)
    {
        public BudgetReserved Reserved { get; } = reserved;

        public int Order { get; } = order;

        public State State { get; set; } = State.Held;

        public long SettledTokens { get; set; }
    }
}
