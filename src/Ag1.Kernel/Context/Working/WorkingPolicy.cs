using Ag1.Contracts.Events;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Context.Working;

/// <summary>
/// The working memory of the next compile (context pass 2B): the profile's own budget when no mode is set (embedders and tests that set
/// none), a fixed mode's share of the window, or Auto's decision. Auto decides at a prompt boundary — the first request of a turn — and
/// at the first compile under a model it has not decided for; between, its decision stands, so the ceiling never moves within a turn.
/// </summary>
internal static class WorkingPolicy
{
    /// <summary>The fewest answers after which a provider that never reported a cached token is taken to keep no cache that works.</summary>
    public const int CacheEvidence = 4;

    /// <summary>The working memory of request <paramref name="number"/> of the current turn.</summary>
    /// <param name="options">The kernel's settings: the window, the answer's reserve, the mode.</param>
    /// <param name="record">What the journal says of the session's working memory.</param>
    /// <param name="profile">The profile's own budget.</param>
    /// <param name="head">The estimated tokens of the stable head.</param>
    /// <param name="margin">The margin the estimates are allowed to err by.</param>
    /// <param name="number">The request's number within its turn.</param>
    public static WorkingChoice Choose(KernelOptions options, WorkingRecord record, ContextBudget profile, int head, int margin, int number)
    {
        int window = options.Context.WindowTokens;
        int output = options.MaxOutputTokens;
        switch (options.Working)
        {
            case null:
                return new WorkingChoice(WorkingMode.None, profile.Target, profile.LowWater, WorkingReason.Setting);
            case { Mode: not WorkingMode.Auto } setting:
                return WorkingModes.Fixed(setting, window, output, margin, head);
            default:
                break;
        }

        int prior = AutoController.Prior(window, options.Provider.SelfHosted);
        bool sameModel = record.LastInputs is { } last && last.Window == window && last.Output == output && last.Prior == prior;
        if (number != 1 && sameModel && record.Current is { Mode: WorkingMode.Auto } standing)
        {
            return new WorkingChoice(WorkingMode.Auto, (int)standing.Ceiling, (int)standing.LowWater, standing.Reason);
        }

        (int fetchBacks, int fetchTurns) = record.Fetches;
        long previous = sameModel && record.Current is { Mode: WorkingMode.Auto } current ? current.Ceiling : 0;
        return AutoController.Decide(new WorkingInputs(
            window,
            output,
            margin,
            head,
            prior,
            previous,
            record.Turns,
            record.TurnsSinceChange,
            fetchBacks,
            fetchTurns,
            record.GrowthPerTurn,
            record.PrefillPerSecond ?? 0,
            record.CacheSeen,
            RewritesFree(options, record),
            record.Rewrites,
            record.LastReached));
    }

    /// <summary>
    /// Whether a rewrite costs nothing on this model: its provider keeps no prompt cache, or, where that is not known for certain, it has
    /// answered <see cref="CacheEvidence"/> times and never reported reading from one.
    /// </summary>
    public static bool RewritesFree(KernelOptions options, WorkingRecord record) =>
        options.CacheFacts is var cache && (!cache.Kept || (!cache.Known && record.Responses >= CacheEvidence && !record.CacheSeen));
}
