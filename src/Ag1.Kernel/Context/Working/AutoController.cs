using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Working;

/// <summary>
/// Auto (context pass 2B): the controller that sets a session's ceiling and low-water mark from what it measures, decided at prompt
/// boundaries only. It is a pure function of <see cref="WorkingInputs"/>, which <c>context.compiled</c> records with every decision, so
/// the same journal gives the same decisions on any build, and a decision can be checked again from its record alone.
/// </summary>
/// <remarks>
/// <para>
/// Prior. Without enough of a session to go by (fewer than two prompts) the ceiling is the model's prior: 48,000 tokens for a model on
/// the owner's own machine or network, at most 62 % of its window (the plan's starting value for the 90K local window, and about what the
/// earlier harness worked in), and 64,000 for a hosted model, at most half of its window (frontier models were shown indifferent between
/// 24K and 48K, and every token is paid for again on every request).
/// </para>
/// <para>
/// Moves, in this order, each at most a quarter of the ceiling and only after <see cref="Dwell"/> prompts without a move. More reads back
/// of stored content than prompts over the last few prompts: the view is too lean, raise by a quarter. No read back over
/// <see cref="FetchWindow"/> prompts while rewrites did happen: the view can be leaner, lower by 15 %. A server that takes longer than
/// <see cref="SlowSeconds"/> seconds to read a whole view: lower to what it reads in that time. A move of less than 5 % is no move.
/// The bounds: at least half the prior, 16,000 tokens and twice the stable head, at most twice the prior, and never beyond the room
/// the window leaves. A quiet stretch lowers the ceiling only while rewrites reach their low-water mark: when what the model needs now
/// keeps the view above it anyway, a lower ceiling would only rewrite more often for nothing. Raising needs at least as many reads back
/// as prompts and lowering needs none over six prompts, so the two never alternate.
/// </para>
/// <para>
/// Low water. A rewrite costs nothing where the provider keeps no cache that works: then it goes to 70 % of the ceiling, losing less each
/// time. Where a cache works, to 55 %, so that rewrites are rare; to 50 % where re-reading the view takes the server more than half a
/// minute. In every case it leaves room for three prompts of the growth measured, and stays within 40 % to 80 % of the ceiling.
/// </para>
/// </remarks>
internal static class AutoController
{
    /// <summary>Prompts between two moves.</summary>
    public const int Dwell = 3;

    /// <summary>Prompts over which reads back are counted.</summary>
    public const int FetchWindow = 6;

    /// <summary>The most seconds a server may take to read a whole view before the ceiling comes down.</summary>
    public const int SlowSeconds = 90;

    /// <summary>The seconds of re-reading above which a rewrite is costly enough to go deeper.</summary>
    public const int CostlySeconds = 30;

    /// <summary>The starting ceiling of a model on the owner's machine or network, and of a hosted model.</summary>
    public const int LocalPrior = 48_000, HostedPrior = 64_000;

    /// <summary>The least ceiling Auto sets, whatever the head.</summary>
    public const int Least = 16_000;

    private const decimal RaiseStep = 1.25m, QuietStep = 0.85m, MaxStep = 0.25m, Hysteresis = 0.05m;

    /// <summary>The prior of a model of <paramref name="window"/> tokens.</summary>
    public static int Prior(int window, bool selfHosted) =>
        selfHosted ? Math.Min(LocalPrior, Floor(window * 0.62m)) : Math.Min(HostedPrior, window / 2);

    /// <summary>Auto's decision from <paramref name="inputs"/>.</summary>
    public static WorkingChoice Decide(WorkingInputs inputs)
    {
        int usable = WorkingModes.Usable((int)inputs.Window, (int)inputs.Output, (int)inputs.Margin);
        int lo = Math.Min(usable, Math.Max(Math.Max(Least, (int)(inputs.Prior / 2)), WorkingModes.Least(usable, (int)inputs.Head)));
        int hi = Math.Max(lo, (int)Math.Min(usable, 2 * inputs.Prior));
        int prior = Math.Clamp((int)inputs.Prior, lo, hi);
        int previous = (int)inputs.PreviousCeiling;
        if (previous <= 0 || inputs.Turns < 2)
        {
            return Choice(inputs, prior, prior < inputs.Prior ? WorkingReason.Room : WorkingReason.Prior);
        }

        (int wanted, WorkingReason reason) = Wanted(inputs, previous);
        int bounded = Math.Clamp(wanted, Floor(previous * (1 - MaxStep)), Floor(previous * (1 + MaxStep)));
        int ceiling = Math.Clamp(bounded, lo, hi);
        if (ceiling < bounded && ceiling == usable)
        {
            reason = WorkingReason.Room;
        }

        // A move too small to matter is none, unless the bounds themselves moved the ceiling (another window, another head).
        bool inBounds = previous >= lo && previous <= hi;
        if (inBounds && Math.Abs(ceiling - previous) < previous * Hysteresis)
        {
            return Choice(inputs, previous, WorkingReason.Hold);
        }

        return Choice(inputs, ceiling, inBounds ? reason : WorkingReason.Room);
    }

    /// <summary>The ceiling the signals ask for, before the step bound, the bounds and the hysteresis.</summary>
    private static (int Wanted, WorkingReason Reason) Wanted(WorkingInputs inputs, int previous)
    {
        (int wanted, WorkingReason reason) = (previous, WorkingReason.Hold);
        if (inputs.TurnsSinceChange >= Dwell)
        {
            if (inputs.FetchTurns >= Dwell && inputs.FetchBacks >= inputs.FetchTurns)
            {
                (wanted, reason) = (Floor(previous * RaiseStep), WorkingReason.FetchBacks);
            }
            else if (inputs.FetchTurns >= FetchWindow && inputs.FetchBacks == 0 && inputs.Rewrites > 0 && inputs.LastReached)
            {
                (wanted, reason) = (Floor(previous * QuietStep), WorkingReason.Quiet);
            }

            if (inputs.PrefillPerSecond is > 0 and var rate && rate * SlowSeconds < wanted)
            {
                (wanted, reason) = ((int)Math.Min(int.MaxValue, rate * SlowSeconds), WorkingReason.SlowPrefill);
            }
        }

        return (wanted, reason);
    }

    /// <summary>The choice with its low-water mark.</summary>
    private static WorkingChoice Choice(WorkingInputs inputs, int ceiling, WorkingReason reason)
    {
        decimal share = inputs.RewritesFree ? 0.70m : 0.55m;
        if (inputs.PrefillPerSecond is > 0 and var rate && ceiling > rate * CostlySeconds)
        {
            share = 0.50m;
        }

        long lowWater = Floor(ceiling * share);
        if (inputs.GrowthPerTurn > 0)
        {
            lowWater = Math.Min(lowWater, ceiling - (3 * inputs.GrowthPerTurn));
        }

        lowWater = Math.Clamp(lowWater, Floor(ceiling * 0.40m), Floor(ceiling * 0.80m));
        return new WorkingChoice(WorkingMode.Auto, ceiling, (int)lowWater, reason, inputs);
    }

    private static int Floor(decimal value) => (int)Math.Floor(value);
}
