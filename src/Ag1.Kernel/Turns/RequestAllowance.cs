using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers.Pricing;
using Ag1.Kernel.Subagents;

namespace Ag1.Kernel.Turns;

/// <summary>
/// Admission to one provider call. Requests may run together when their combined
/// allowances fit. Release only after the journal can show the actual cost, or on failure.
/// </summary>
internal sealed class RequestAllowance(KernelPorts ports, KernelOptions options, SessionId session) : IDisposable
{
    private IDisposable? _claim;
    private TurnTaking.Seat? _seat;

    public async ValueTask EnterAsync(CancellationToken cancellationToken)
    {
        if (ports.Spend is ISpendCoordinator coordinator && options.Metered?.Price?.Free != true)
        {
            long ceiling = Ceiling(options);
            if (TurnTaking.Current is { Holding: true } seat)
            {
                _claim = await coordinator.AdmitAsync(session, ceiling, seat.WaitForSpendAsync, cancellationToken).ConfigureAwait(false);
                _seat = seat;
                seat.SpendClaimed = _claim is not null;
            }
            else
            {
                _claim = await coordinator.AdmitAsync(session, ceiling, null, cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            await UsageMeter.CheckAsync(ports, options, session, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>No claim during a retry delay. The next attempt checks the updated balance again.</summary>
    public void Release()
    {
        if (_seat is not null)
        {
            _seat.SpendClaimed = false;
            _seat = null;
        }

        Interlocked.Exchange(ref _claim, null)?.Dispose();
    }

    public void Dispose() => Release();

    /// <summary>
    /// A scheduling allowance, never a charge. Take the highest applicable rate in any tier or period,
    /// including cache writes. Keep a whole input window plus the configured output ceiling.
    /// </summary>
    internal static long Ceiling(KernelOptions options)
    {
        if (options.Metered?.Price is not { Free: false } price || price.Check() is not null)
        {
            return 0;
        }

        long input = 0;
        long output = 0;
        foreach (PricePeriod period in price.Periods)
        {
            Include(period.Rates);
            Include(period.LongContext?.Rates);
            Include(period.OffPeak?.Rates);
        }

        decimal maximum = ((decimal)input * options.Context.WindowTokens) + ((decimal)output * options.MaxOutputTokens);
        return (long)Math.Min(long.MaxValue, maximum);

        void Include(TokenRates? rates)
        {
            if (rates is null)
            {
                return;
            }

            input = Math.Max(input, Math.Max(rates.Input ?? 0, rates.CacheRead ?? 0));
            input = Math.Max(input, Math.Max(rates.CacheWrite ?? 0, rates.CacheWriteLong ?? 0));
            output = Math.Max(output, rates.Output ?? 0);
        }
    }
}
