using Ag1.Contracts.Events;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// What the session's journal says about its working memory (context pass 2B): the decision in force, and the signals Auto decides from —
/// prompts, reads back of stored content per prompt, growth of the view per prompt, the provider's cache, the server's reading speed, the
/// rewrites — and when the last request left, which tells the rewrite scheduler whether the provider's cache has gone cold. Everything here
/// is folded from journaled events, so a session reopened, or replayed, decides exactly as it did.
/// </summary>
internal sealed class WorkingRecord
{
    /// <summary>How many recent prompts the reads back and the growth are kept for.</summary>
    public const int Kept = 6;

    /// <summary>How many recent requests the growth per request is kept for.</summary>
    public const int RequestsKept = 8;

    /// <summary>The fewest tokens of a prompt read whose speed is taken as the server's.</summary>
    public const int MeasuredTokens = 1_024;

    private readonly Queue<(int Fetched, long Growth)> _turns = new();
    private readonly Queue<long> _requests = new();
    private int _fetched;
    private long _growth;
    private long? _lastInView;
    private long? _lastCounted;
    private bool _open;
    private bool _rewrote;

    /// <summary>The working memory of the last compile that recorded one; null before any.</summary>
    public WorkingReport? Current { get; private set; }

    /// <summary>The inputs of the last decision Auto made; null before any.</summary>
    public WorkingInputs? LastInputs { get; private set; }

    /// <summary>How many prompts the session has had.</summary>
    public int Turns { get; private set; }

    /// <summary>How many prompts since the ceiling last moved.</summary>
    public int TurnsSinceChange { get; private set; }

    /// <summary>How many rewrites of sent context the session has had: the rebases under pressure, whatever made them.</summary>
    public int Rewrites { get; private set; }

    /// <summary>How many answers the session has had.</summary>
    public int Responses { get; private set; }

    /// <summary>Whether the provider ever reported reading part of a request from its cache.</summary>
    public bool CacheSeen { get; private set; }

    /// <summary>The tokens a second the server read the last measured prompt at; null before one was measured.</summary>
    public long? PrefillPerSecond { get; private set; }

    /// <summary>When the last request left; null before any.</summary>
    public DateTimeOffset? LastRequestUtc { get; private set; }

    /// <summary>The estimate of the request that made the last rewrite, as its target measured it; null before any.</summary>
    public long? AfterRewrite { get; private set; }

    /// <summary>Whether the last rewrite brought the view down to its low-water mark; true before any.</summary>
    public bool LastReached { get; private set; } = true;

    /// <summary>The estimate of the last compiled request; null before any.</summary>
    public long? LastInView => _lastInView;

    /// <summary>The reads back over the completed prompts kept, and how many prompts that is.</summary>
    public (int FetchBacks, int Turns) Fetches => (_turns.Sum(static turn => turn.Fetched), _turns.Count);

    /// <summary>The average growth of the view per completed prompt kept; 0 before one.</summary>
    public long GrowthPerTurn => _turns.Count == 0 ? 0 : _turns.Sum(static turn => turn.Growth) / _turns.Count;

    /// <summary>The largest growth of the view from one request to the next, over the recent requests; 0 before two.</summary>
    public long GrowthPerRequest => _requests.Count == 0 ? 0 : _requests.Max();

    /// <summary>Takes in one event of the session's journal, which occurred at <paramref name="occurredUtc"/>.</summary>
    public void Apply(EventPayload payload, DateTimeOffset occurredUtc)
    {
        switch (payload)
        {
            case TurnStarted:
                Close();
                (_open, _fetched, _growth) = (true, 0, 0);
                Turns++;
                TurnsSinceChange++;
                break;
            case TurnEnded:
                Close();
                break;
            case ContextRebased rebased:
                Rewrites += rebased.Reason == RebaseReason.Pressure || rebased.Rewrite is not null ? 1 : 0;
                LastReached = rebased.Rewrite?.ReachedLowWater ?? LastReached;
                _rewrote = true;

                // What was sent changed: the next growth is counted from the view after it, not from before it.
                _lastInView = _lastCounted = null;
                break;
            case ContextCompiled compiled:
                Compiled(compiled);
                break;
            case TurnModelRequested:
                LastRequestUtc = occurredUtc;
                break;
            case TurnModelResponded responded:
                Responses++;
                CacheSeen |= responded.CachedInputTokens > 0;
                if (responded is { PrefillTokens: >= MeasuredTokens and var tokens, PrefillMicros: > 0 and var micros })
                {
                    PrefillPerSecond = Math.Max(1, tokens * 1_000_000L / micros);
                }

                break;
            default:
                break;
        }
    }

    private void Compiled(ContextCompiled compiled)
    {
        if (compiled.Compile is not { } report)
        {
            return;
        }

        if (report.Working is { } working)
        {
            TurnsSinceChange = Current is { } before && before.Ceiling == working.Ceiling && before.Mode == working.Mode ? TurnsSinceChange : 0;
            Current = working;
            LastInputs = working.Inputs ?? LastInputs;
        }

        _fetched = Math.Max(_fetched, report.FetchedBack ?? 0);
        long inView = compiled.Stats.ExactTokens ?? compiled.Stats.EstimatedTokens;

        // The window takes the whole request; the target, its low-water mark and the hard limit only what the target measures: without the
        // harness states kept in place where they stand outside it (CompileOptions.StatesOffTarget). The growth per request is the window's,
        // the growth per prompt the low-water mark's room, the estimate after a rewrite the hard limit's.
        long counted = inView - Context.Working.RewriteScheduler.OffTarget(compiled);
        if (_lastInView is { } last && !report.Rebase)
        {
            long delta = Math.Max(0, inView - last);
            _growth += Math.Max(0, counted - (_lastCounted ?? counted));
            _requests.Enqueue(delta);
            if (_requests.Count > RequestsKept)
            {
                _requests.Dequeue();
            }
        }

        _lastInView = inView;
        _lastCounted = counted;
        AfterRewrite = _rewrote ? counted : AfterRewrite;
        _rewrote = false;
    }

    /// <summary>The prompt that was open is complete: its reads back and its growth are kept.</summary>
    private void Close()
    {
        if (!_open)
        {
            return;
        }

        _open = false;
        _turns.Enqueue((_fetched, _growth));
        if (_turns.Count > Kept)
        {
            _turns.Dequeue();
        }
    }
}
