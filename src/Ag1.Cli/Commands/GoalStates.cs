using Ag1.Cli.Hosting;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// A session's goal in plain words (2026-12-10), for <c>ag1s session list</c> and a session's own summary line: what state the goal is
/// in, and for a stall or a pause why. The phase and the run state come from <c>session.list</c>; the reason of a stall from
/// <c>goal.read</c>, asked only for a goal that is stalled.
/// </summary>
internal static class GoalStates
{
    /// <summary>
    /// What <see cref="StallReasonAsync(Func{GoalReadBody, CancellationToken, Task{GoalStatusBody}}, SessionInfoBody, CancellationToken)"/>
    /// gives for a stalled goal whose <c>goal.read</c> failed, followed by the error's code (review of 2026-12-10).
    /// </summary>
    public const string Unreadable = "unreadable:";

    /// <summary>
    /// The goal's state as one word or two, as <c>--json</c> gives it: <c>working</c>, <c>stalled</c>, ...; <c>unknown</c> when
    /// <paramref name="stallReason"/> says its <c>goal.read</c> failed; null with no goal.
    /// </summary>
    public static string? State(SessionInfoBody one, string? stallReason = null)
    {
        ArgumentNullException.ThrowIfNull(one);
        return one.Goal switch
        {
            null => null,
            _ when ReadError(stallReason) is not null => "unknown",
            "planning" => "planning",
            "planSubmitted" => "planWaitsForApproval",
            "executing" => Active(one) ? "working" : "workingNoTurn",
            "verifying" => "checking",
            "committing" => "completing",
            "reviewRequired" => "waitingForReview",
            "stalled" => one.Run switch
            {
                SessionRunStates.PausedAtLimit => "pausedAtLimit",
                SessionRunStates.Paused => "paused",
                _ => "stalled",
            },
            "completed" => "completed",
            "abandoned" => "abandoned",
            { } other => other,
        };
    }

    /// <summary>
    /// The goal's state in words, with the reason of a stall or pause when <paramref name="stallReason"/> gives it (as <c>goal.read</c>
    /// does); null with no goal.
    /// </summary>
    public static string? Words(SessionInfoBody one, string? stallReason)
    {
        ArgumentNullException.ThrowIfNull(one);
        return State(one, stallReason) switch
        {
            null => null,
            "unknown" => $"unknown: its state could not be read ({ReadError(stallReason)})",
            "planning" => "planning",
            "planWaitsForApproval" => "its plan waits for your approval",
            "working" => "working",
            "workingNoTurn" => $"working, but no turn runs now; 'ag1s goal continue {one.SessionId}' starts the next",
            "checking" => "checking its work",
            "completing" => "completing",
            "waitingForReview" => $"waits for your review; 'ag1s goal review {one.SessionId} accept|return' answers it",
            "pausedAtLimit" => $"paused at a limit of its budget; 'ag1s goal resume {one.SessionId}' with new limits goes on",
            "paused" when string.Equals(stallReason, "continuationRefused", StringComparison.Ordinal) => $"the next automatic turn could not start. Check the error and run 'ag1s goal resume {one.SessionId}'",
            "paused" => $"paused by the owner; 'ag1s goal resume {one.SessionId}' goes on",
            "stalled" => "stalled" + (Reason(stallReason) is { } why ? ": " + why : string.Empty) + $"; 'ag1s goal resume {one.SessionId}' goes on",
            "completed" => "completed",
            "abandoned" => "abandoned",
            { } other => other,
        };
    }

    /// <summary>Why a goal stalled, in words, from <c>goal.read</c>'s stall reason; null when there is none or it could not be read.</summary>
    public static string? Reason(string? stallReason) => stallReason switch
    {
        null => null,
        _ when ReadError(stallReason) is not null => null,
        "noProgress" => "no progress in three turns in a row",
        "repetition" => "the repetition guard blocked the same call a second time",
        "budgetExhausted" => "a limit of its budget was reached",
        "usageUnresolved" => "requests never reported their usage; 'ag1s budget resolve' reviews them",
        "continuationRefused" => "the next automatic turn could not start",
        "paused" => "paused by the owner",
        { } other => other,
    };

    /// <summary>The reason of the session's stall, asked of <c>goal.read</c> only when its goal is stalled; null otherwise.</summary>
    public static Task<string?> StallReasonAsync(HostLink link, SessionInfoBody one, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(link);
        return StallReasonAsync((read, token) => link.CallAsync<GoalReadBody, GoalStatusBody>(UiMethods.GoalRead, read, token), one, cancellationToken);
    }

    /// <summary>
    /// The reason of the session's stall, asked of <paramref name="read"/> only when its goal is stalled; null otherwise. A read the Host
    /// refuses gives <see cref="Unreadable"/> and the error's code (review of 2026-12-10): the installer and the dev runner read
    /// <c>session list</c> to learn whether a turn runs, so one goal that cannot be read must not hide every session.
    /// </summary>
    public static async Task<string?> StallReasonAsync(Func<GoalReadBody, CancellationToken, Task<GoalStatusBody>> read, SessionInfoBody one, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(one);
        if (!string.Equals(one.Goal, "stalled", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            GoalStatusBody status = await read(new GoalReadBody(one.SessionId), cancellationToken).ConfigureAwait(false);
            return status.Goal?.StallReason;
        }
        catch (HostCallException failed) when (failed.Code.Length > 0)
        {
            return Unreadable + failed.Code;
        }
    }

    /// <summary>The error code of a stall reason that says <c>goal.read</c> failed; null for any other.</summary>
    private static string? ReadError(string? stallReason) =>
        stallReason is not null && stallReason.StartsWith(Unreadable, StringComparison.Ordinal) ? stallReason[Unreadable.Length..] : null;

    /// <summary>Whether a turn of the session runs, or the Host carries its goal on between turns.</summary>
    private static bool Active(SessionInfoBody one) =>
        one.Busy == true || one.Run is SessionRunStates.Running or SessionRunStates.NeedsApproval;
}
