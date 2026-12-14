using System.Globalization;

namespace Ag1.LiveSmoke;

/// <summary>
/// The run's token budget, in weighted tokens: uncached input and cache writes at full weight, cache reads at a tenth (rounded up),
/// and output at full weight. Before each request it reserves the most that request could cost, its whole prompt at full weight as
/// if nothing were cached plus its <c>max_tokens</c>, and refuses it when the spend so far and that reservation would pass the budget.
/// After the response it charges what the provider reported; output it could not see the end of (a stream cut short) is charged at
/// <c>max_tokens</c>, and a request that failed without a word of usage is charged its whole reservation unless the API refused it
/// with a 4xx before generating. One request at a time, never more than the request limit.
/// </summary>
/// <remarks>
/// The bound on a prompt it has not seen counted: a counted request's prompt and output, plus one token for every byte of the new
/// body past the bytes it shares with that request's body (a token is at least one byte of the text it stands for); each of the last
/// few counted requests gives such a bound, and the least is taken, so that a subagent's or a compaction's request between two of a
/// session's own does not make the next one look new. With no request counted yet, one token per byte of the body.
/// </remarks>
internal sealed class TokenBudget
{
    private const int References = 8;

    private readonly Lock _gate = new();
    private readonly List<Reference> _references = [];
    private bool _inFlight;
    private long _spent;
    private int _sent;

    /// <summary>A budget of <paramref name="budget"/> weighted tokens over at most <paramref name="maxRequests"/> requests.</summary>
    public TokenBudget(long budget, int maxRequests)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budget);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRequests);
        Budget = budget;
        MaxRequests = maxRequests;
    }

    /// <summary>The budget.</summary>
    public long Budget { get; }

    /// <summary>The most requests.</summary>
    public int MaxRequests { get; }

    /// <summary>What has been charged so far.</summary>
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

    /// <summary>How many requests were let through.</summary>
    public int Sent
    {
        get
        {
            lock (_gate)
            {
                return _sent;
            }
        }
    }

    /// <summary>Whether the charges passed the budget, which the reservations are there to prevent.</summary>
    public bool Exceeded => Spent > Budget;

    /// <summary>The weight of <paramref name="usage"/>.</summary>
    public static long Weighted(UsageFigures usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        return usage.Input + usage.CacheCreation + ((usage.CacheRead + 9) / 10) + usage.Output;
    }

    /// <summary>The most a request with this body and output limit could cost, input at full weight.</summary>
    public long Reservation(ReadOnlySpan<byte> body, long maxTokens)
    {
        lock (_gate)
        {
            return InputBound(body) + maxTokens;
        }
    }

    /// <summary>
    /// Lets a request through and reserves for it, or says why not. A request let through must be closed with
    /// <see cref="Close"/>.
    /// </summary>
    /// <param name="body">The request's body.</param>
    /// <param name="maxTokens">Its <c>max_tokens</c>.</param>
    /// <param name="reserved">What was reserved for it.</param>
    /// <returns>Null when it may go; otherwise why it may not.</returns>
    public string? TryOpen(ReadOnlySpan<byte> body, long maxTokens, out long reserved)
    {
        lock (_gate)
        {
            long input = InputBound(body);
            reserved = input + maxTokens;
            if (_inFlight)
            {
                return "another request is in flight; the gate sends one at a time";
            }

            if (_sent >= MaxRequests)
            {
                return string.Create(CultureInfo.InvariantCulture, $"the run has made {_sent} requests, the most it may make");
            }

            if (_spent + reserved > Budget)
            {
                return string.Create(CultureInfo.InvariantCulture, $"budget: {_spent} of {Budget} weighted tokens spent, and the next request could cost up to {reserved} ({input} of input at full weight and max_tokens {maxTokens})");
            }

            _inFlight = true;
            _sent++;
            return null;
        }
    }

    /// <summary>Charges a request that was let through, and returns the charge.</summary>
    /// <param name="body">Its body.</param>
    /// <param name="maxTokens">Its <c>max_tokens</c>.</param>
    /// <param name="reserved">What <see cref="TryOpen"/> reserved for it.</param>
    /// <param name="usage">The usage it reported; null when it reported none.</param>
    /// <param name="complete">Whether its response ended with <c>message_stop</c>.</param>
    /// <param name="refusedBeforeGenerating">Whether the API answered with a 4xx status and no usage: nothing was generated.</param>
    public long Close(ReadOnlySpan<byte> body, long maxTokens, long reserved, UsageFigures? usage, bool complete, bool refusedBeforeGenerating)
    {
        lock (_gate)
        {
            _inFlight = false;
            long charge;
            if (usage is null)
            {
                charge = refusedBeforeGenerating ? 0 : reserved;
            }
            else
            {
                UsageFigures counted = complete ? usage : usage with { Output = Math.Max(usage.Output, maxTokens) };
                charge = Weighted(counted);
                _references.Add(new Reference(body.ToArray(), counted.Prompt, counted.Output));
                if (_references.Count > References)
                {
                    _references.RemoveAt(0);
                }
            }

            _spent += charge;
            return charge;
        }
    }

    private long InputBound(ReadOnlySpan<byte> body)
    {
        long bound = body.Length;
        foreach (Reference known in _references)
        {
            int common = body.CommonPrefixLength(known.Body);
            bound = Math.Min(bound, known.Prompt + known.Output + (body.Length - common));
        }

        return bound;
    }

    private sealed record Reference(byte[] Body, long Prompt, long Output);
}
