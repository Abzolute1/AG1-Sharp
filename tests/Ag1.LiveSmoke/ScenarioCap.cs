using System.Globalization;

namespace Ag1.LiveSmoke;

/// <summary>
/// One extended scenario's own limits, beside the run's budget: at most <see cref="MaxRequests"/> requests, and no request once its
/// charges have reached <see cref="MaxTokens"/> weighted tokens. A scenario that runs away is stopped at its own cap and cannot spend
/// the run; the next scenario starts with its own. The cap can be passed by the one request that reaches it, which the run's
/// budget has reserved for in full (its whole prompt at full weight and its <c>max_tokens</c>): the run's budget is the hard
/// ceiling, the caps share it out. (A reservation is a bound, not a forecast: a request after the harness rewrote the history can
/// reserve tens of thousands of tokens it will mostly read from the cache, so the caps do not reserve.)
/// </summary>
internal sealed class ScenarioCap
{
    private readonly Lock _gate = new();
    private long _spent;
    private int _sent;

    /// <summary>A cap of <paramref name="maxRequests"/> requests and <paramref name="maxTokens"/> weighted tokens.</summary>
    public ScenarioCap(int maxRequests, long maxTokens)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRequests);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTokens);
        MaxRequests = maxRequests;
        MaxTokens = maxTokens;
    }

    /// <summary>The most requests.</summary>
    public int MaxRequests { get; }

    /// <summary>The most weighted tokens.</summary>
    public long MaxTokens { get; }

    /// <summary>The first refusal, when one came: the scenario stops there.</summary>
    public string? Stop { get; private set; }

    /// <summary>What has been charged to it.</summary>
    public long Spent
    {
        get
        {
            lock (_gate)
            {
                return _spent;
            }
        }
    }

    /// <summary>Lets the next request through, or says why not (and remembers the first why).</summary>
    public string? TryOpen()
    {
        lock (_gate)
        {
            string? why = _sent >= MaxRequests
                ? string.Create(CultureInfo.InvariantCulture, $"the scenario's cap: it has made {_sent} requests, its most")
                : _spent >= MaxTokens
                    ? string.Create(CultureInfo.InvariantCulture, $"the scenario's cap: it has spent {_spent} weighted tokens, its most is {MaxTokens}")
                    : null;
            if (why is null)
            {
                _sent++;
            }
            else
            {
                Stop ??= why;
            }

            return why;
        }
    }

    /// <summary>Charges a request it let through.</summary>
    public void Charge(long charge)
    {
        lock (_gate)
        {
            _spent += charge;
        }
    }
}
