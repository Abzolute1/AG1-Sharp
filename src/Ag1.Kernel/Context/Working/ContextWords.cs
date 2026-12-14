using System.Globalization;
using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Working;

/// <summary>
/// The working memory and the last rewrite in one plain sentence each, for the context panel (context pass 2B), such as "Kept at 48K: the
/// model reads back little and rewrites are free on this model." Every sentence is made from journaled figures alone, so the panel says
/// the same of a session whenever it is asked.
/// </summary>
public static class ContextWords
{
    /// <summary>Why the working memory of <paramref name="working"/> is what it is; <paramref name="inputs"/> are Auto's last.</summary>
    public static string Reason(WorkingReport? working, WorkingInputs? inputs, long target)
    {
        if (working is null)
        {
            return $"Works in {K(target)}, this model's default share of its window.";
        }

        string ceiling = K(working.Ceiling);
        if (working.Mode != WorkingMode.Auto)
        {
            return working.Reason == WorkingReason.Room
                ? $"Held at {ceiling}: that is all the room the window leaves after the answer."
                : working.Mode switch
                {
                    WorkingMode.Lean => $"Lean: works in {ceiling}, a small share of this model's window. Requests stay fast; the model reads back more.",
                    WorkingMode.Balanced => $"Balanced: works in {ceiling}, about half of this model's window.",
                    WorkingMode.Roomy => $"Roomy: works in {ceiling}, most of this model's window. Fewer reads back; slower and costlier requests.",
                    _ => $"Fixed at {ceiling}, as set.",
                };
        }

        return working.Reason switch
        {
            WorkingReason.Prior => $"Starting at {ceiling}, the usual for this model; it adjusts as the session shows what it needs.",
            WorkingReason.FetchBacks => $"Raised to {ceiling}: the model has been reading back stored results often.",
            WorkingReason.Quiet => $"Lowered to {ceiling}: the model has read nothing back for a while.",
            WorkingReason.SlowPrefill => $"Lowered to {ceiling}: this model takes more than a minute and a half to read a full view.",
            WorkingReason.Room => $"Held at {ceiling}: that is all the room the window leaves after the answer.",
            _ => $"Kept at {ceiling}: {Holding(inputs)}.",
        };
    }

    /// <summary>
    /// Where Auto starts a model's sessions before any of them has shown what it needs, in one sentence (2026-12-03), such as "Starts at
    /// 48K for a model on this PC and adjusts as each session shows what it needs." <paramref name="where"/> names where the model runs,
    /// such as "a model on this PC" or "a cloud model". A Host reads it through <see cref="ContextViewState.Starting"/>.
    /// </summary>
    public static string Starting(int window, bool selfHosted, string where)
    {
        int prior = AutoController.Prior(window, selfHosted);
        string share = selfHosted ? "most of this model's window" : "half of this model's window";
        return prior == (selfHosted ? AutoController.LocalPrior : AutoController.HostedPrior)
            ? $"Starts at {K(prior)} for {where} and adjusts as each session shows what it needs."
            : $"Starts at {K(prior)}, {share}, and adjusts as each session shows what it needs.";
    }

    /// <summary>The last rewrite in a sentence: what it was for, how far the view came down, and what it cost the provider's cache.</summary>
    public static string Rewrite(ContextRebased rebased)
    {
        string range = $"from {K(rebased.TokensBefore)} to {K(rebased.TokensAfter)} of conversation";
        string sentence = rebased.Rewrite switch
        {
            { Trigger: RewriteTrigger.PromptBoundary } => $"Made room at a new prompt: the view was over its ceiling and went {range}",
            { Trigger: RewriteTrigger.Headroom } => $"Made room during a turn, so that the next request would fit: {range}",
            { Trigger: RewriteTrigger.ColdCache, IdleSeconds: { } idle } => $"Tidied for free after {Idle(idle)} idle, when the provider's cache had expired: {range}",
            { Trigger: RewriteTrigger.ColdCache } => $"Tidied for free at a new prompt, as this provider keeps no prompt cache: {range}",
            _ => rebased.Reason switch
            {
                RebaseReason.CompactionActivated => "Summarised the earlier conversation to make room",
                RebaseReason.ConfigurationChanged => "Rebuilt for another model or setup",
                RebaseReason.Resumed => "Rebuilt when the session was reopened under another setup",
                _ => $"Made room: {range}",
            },
        };
        if (rebased.Rewrite is { } rewrite && rewrite.Trigger != RewriteTrigger.ColdCache && rewrite.CacheLostTokens > 0)
        {
            sentence += $"; the provider read {K(rewrite.CacheLostTokens)} again without its cache";
        }

        return rebased.Rewrite is { ReachedLowWater: false } ? sentence + ". What the model needs now kept it above its low-water mark." : sentence + ".";
    }

    /// <summary>Tokens as a person reads them: 48K, 1.2M, or the count itself below a thousand.</summary>
    public static string K(long tokens) => tokens switch
    {
        >= 1_000_000 => string.Create(CultureInfo.InvariantCulture, $"{tokens / 1_000_000m:0.#}M"),
        >= 1_000 => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(tokens / 1_000m, MidpointRounding.AwayFromZero):0}K"),
        _ => tokens.ToString(CultureInfo.InvariantCulture),
    };

    private static string Holding(WorkingInputs? inputs)
    {
        if (inputs is null)
        {
            return "it holds until the next prompt";
        }

        if (inputs.TurnsSinceChange < AutoController.Dwell && inputs.PreviousCeiling > 0)
        {
            return "it changed a moment ago and settles first";
        }

        string reads = inputs.FetchBacks == 0 ? "the model reads back little" : "the model reads back now and then";
        return inputs.RewritesFree ? reads + " and rewrites are free on this model"
            : inputs.CacheSeen ? reads + ", and rewrites would cost the provider's cache"
            : reads;
    }

    private static string Idle(long seconds) => seconds >= 3_600
        ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 3_600} h {seconds % 3_600 / 60} min")
        : string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, seconds / 60)} min");
}
