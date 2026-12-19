using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Goals;

/// <summary>
/// A goal's state, budgets and checks in plain words (row D-P8-87): what the tracker says, for a reader who reads it once. No phase
/// name, reason code or id of the Host's is shown as it is spelled on the wire.
/// </summary>
public static class GoalWords
{
    /// <summary>What Keep going sends: the goal's own words stay in the model's view, so this only asks it to go on.</summary>
    public const string KeepGoingPrompt = "Keep working toward the goal until it is done.";

    /// <summary>Whether a phase is one of a goal that has ended.</summary>
    public static bool Ended(string phase) => phase is "completed" or "abandoned";

    /// <summary>Whether a phase is one of a goal at work: it plans, works, checks or finishes.</summary>
    public static bool AtWork(string phase) => phase is "planning" or "planSubmitted" or "executing" or "verifying" or "committing";

    /// <summary>The state's name and one sentence of what it means and what the owner may do.</summary>
    public static (string Title, string Line) State(GoalStateBody goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        bool waiting = !goal.TurnOpen;
        return goal.Phase switch
        {
            "planning" => ("Planning", "Reading and planning. Nothing changes until you approve a plan."),
            "planSubmitted" => ("Plan ready for your review", "Review it above the message box. Nothing changes until you approve it."),
            "executing" or "verifying" or "committing" when waiting => ("Waiting for you", Waiting(goal.LastTurn)),
            "executing" => ("Working", "Working toward the goal. When a turn ends before it is done, the next starts by itself."),
            "verifying" => ("Checking", "Running the checks on the work."),
            "committing" => ("Finishing", "Making sure the checks still pass on the files as they are."),
            "reviewRequired" => ("Waiting for your review", "The work could not be confirmed by its checks alone. Accept it, or return it to the work."),
            "stalled" => Stalled(goal),
            "completed" => ("Done", "The goal is complete."),
            "abandoned" => ("Cancelled", "The goal was cancelled. What it changed stays as it is."),
            _ => ("Working", "Working toward the goal."),
        };
    }

    /// <summary>
    /// Why a goal at work waits for the owner, from how its last turn ended (plan revision 171): the harness carries a goal from turn to
    /// turn by itself, so it waits only when a turn failed or was stopped, or the model had nothing more to do unasked.
    /// </summary>
    public static string Waiting(string? lastTurn) => lastTurn switch
    {
        "failed" => "Its last turn failed. Keep going tries again, or write to it.",
        "cancelled" => "Its turn was stopped. Keep going sends it back to work.",
        "interrupted" => "The background service stopped while it worked. Keep going picks it up again.",
        "refusal" => "The model declined to go on. Write to it, or cancel the goal.",
        "maxTokens" => "The model's answer was cut at its length limit. Keep going sends it back to work.",
        "endTurn" => "The model answered three times in a row without doing anything. Keep going sends it back to work, or write to it.",
        "requestLimit" => "Its last turn stopped at its limit of model requests and did not go on by itself. Keep going sends it back to work.",
        _ => "The model stopped before the goal was done. Keep going sends it back to work, or write to it.",
    };

    /// <summary>
    /// Which limit of a goal is reached, or closest to it, in words: <c>token</c>, <c>time</c>, <c>tool call</c> or <c>request</c>, as in
    /// "its token limit"; a budget without a limit is never the one (row D-P8-115).
    /// </summary>
    public static string SpentBudget(GoalStateBody goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        (double share, string name)[] shares =
        [
            (Share(goal.Spent.Tokens ?? 0, goal.Limits.Tokens), "token"),
            (Share(goal.Spent.WallClockMs ?? 0, goal.Limits.WallClockMs), "time"),
            (Share(goal.Spent.ToolCalls ?? 0, goal.Limits.ToolCalls), "tool call"),
            (Share(goal.Spent.ModelRequests ?? 0, goal.Limits.ModelRequests), "request"),
        ];
        return shares.OrderByDescending(static one => one.share).First().name;
    }

    /// <summary>How much of a budget is spent, from 0 to 1; 0 for one without a limit.</summary>
    public static double Share(long spent, long? limit) => limit is not > 0 ? 0 : Math.Clamp(spent / (double)limit.Value, 0, 1);

    /// <summary>A verifier's latest result in words: <c>Passed</c>, <c>Failed</c>, <c>Not run yet</c>, <c>Out of date</c>.</summary>
    public static string Check(GoalVerifierBody verifier)
    {
        ArgumentNullException.ThrowIfNull(verifier);
        string status = verifier.Status switch
        {
            "passed" => "Passed",
            "failed" => "Failed",
            "noTests" => "Found no tests",
            "timedOut" => "Ran out of time",
            "inconclusive" => "Could not tell",
            "notRun" => "Not run yet",
            _ => "Not run yet",
        };
        return verifier.Stale && verifier.Status is not "notRun" ? status + ", out of date" : status;
    }

    /// <summary>A time of work: <c>under a minute</c>, <c>12 min</c>, <c>1 h 12 min</c>, <c>16 h</c>.</summary>
    public static string Duration(long milliseconds)
    {
        long minutes = Math.Max(0, milliseconds) / 60_000;
        return minutes switch
        {
            0 => "under a minute",
            < 60 => string.Create(CultureInfo.CurrentCulture, $"{minutes} min"),
            _ when minutes % 60 == 0 => string.Create(CultureInfo.CurrentCulture, $"{minutes / 60} h"),
            _ => string.Create(CultureInfo.CurrentCulture, $"{minutes / 60} h {minutes % 60} min"),
        };
    }

    /// <summary>A count in short form: <c>950</c>, <c>12K</c>, <c>1.2M</c>.</summary>
    public static string Compact(long count) => count switch
    {
        < 1_000 => count.ToString("N0", CultureInfo.CurrentCulture),
        < 1_000_000 => (count / 1_000d).ToString("0.#", CultureInfo.CurrentCulture) + "K",
        _ => (count / 1_000_000d).ToString("0.#", CultureInfo.CurrentCulture) + "M",
    };

    /// <summary>The budget's name when it is one of the presets, <c>No limit</c> for none; <c>Custom budget</c> otherwise.</summary>
    public static string BudgetName(GoalBudgetBody limits) =>
        GoalPreset.Unlimited(limits) ? GoalPreset.NoLimit.Label
        : GoalPreset.Offered.FirstOrDefault(preset => preset.Budgets == limits) is { } preset ? preset.Label + " budget" : "Custom budget";

    /// <summary>Whether the goal is paused at a limit of its budget (row D-P8-115), which the owner can raise or remove.</summary>
    public static bool AtLimit(GoalStateBody? goal) => goal is { Phase: "stalled", StallReason: "budgetExhausted" };

    /// <summary>Whether the owner paused the goal (row D-P8-115).</summary>
    public static bool Paused(GoalStateBody? goal) => goal is { Phase: "stalled", StallReason: "paused" };

    private static (string, string) Stalled(GoalStateBody goal) => goal.StallReason switch
    {
        "budgetExhausted" => ("Paused at its limit", $"It reached its {SpentBudget(goal)} limit. Add more, or continue without limit; what it did stays."),
        "continuationRefused" => ("Paused", "The next automatic turn could not start. Check the error, then resume the goal."),
        "paused" => ("Paused", "You paused it. Nothing runs until you resume it."),
        "noProgress" => ("Stalled", "Three turns in a row changed nothing. Resume to let it try again, or cancel it."),
        "repetition" => ("Stalled", "It kept repeating a step that was blocked. Resume to let it try again, or cancel it."),
        "usageUnresolved" => ("Stalled", "Some model requests never reported what they used. Resume counts them in full and lets it go on."),
        _ => ("Stalled", "It stopped and waits for you. Resume it, or cancel it."),
    };
}
