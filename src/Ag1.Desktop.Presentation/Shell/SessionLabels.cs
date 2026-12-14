namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// What <c>session.list</c> says of a session beyond its state (the Host's session housekeeping of 2026-12-03): the owner's labels
/// (pinned, archived, renamed), whether a turn or a question of it is open, and how many of its agents work.
/// </summary>
/// <param name="Pinned">Pinned to the top of the list.</param>
/// <param name="Archived">Archived: listed only when asked for.</param>
/// <param name="Busy">A turn the Host was sent for it has not ended.</param>
/// <param name="Asking">A question of it waits for the owner's answer.</param>
/// <param name="Renamed">Its title is the owner's own.</param>
/// <param name="Agents">Its agents limit in force; 0 when the Host did not say.</param>
/// <param name="AgentsRunning">How many of its subagents run now.</param>
/// <param name="Ultra">Whether its turns run as Ultra orchestrations.</param>
/// <param name="Repository">Whether its folder is in a Git repository, as the Host read it (2026-12-03).</param>
/// <param name="Branch">The repository's current branch, as the Host read it; null when none is checked out or it is no repository.</param>
/// <param name="Goal">The phase of its latest goal as the Host spells it (row D-P8-87); null when it never had one.</param>
public sealed record SessionLabels(bool Pinned, bool Archived, bool Busy, bool Asking, bool Renamed, int Agents, int AgentsRunning, bool Ultra, bool Repository = false, string? Branch = null, string? Goal = null)
{
    /// <summary>Whether its latest goal is at work: planning, working, checking or finishing.</summary>
    public bool GoalAtWork => Goal is "planning" or "planSubmitted" or "executing" or "verifying" or "committing";

    /// <summary>Whether its latest goal is done.</summary>
    public bool GoalDone => Goal is "completed";

    /// <summary>The branch line of a repository with no branch checked out.</summary>
    public const string NoBranch = "No branch checked out";

    /// <summary>No labels: what an older Host's list amounts to.</summary>
    public static SessionLabels None { get; } = new(false, false, false, false, false, 0, 0, false);

    /// <summary>The Environment section's branch line: the branch, or that none is checked out; empty when the folder is no repository.</summary>
    public string BranchLine => !Repository ? string.Empty : Branch is { Length: > 0 } branch ? branch : NoBranch;

    /// <summary>The counter of the Workers section: <c>3 of 4 agents working</c>; empty when none works.</summary>
    public string AgentsLine => AgentsRunning > 0 && Agents > 0
        ? string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{AgentsRunning} of {Agents} agents working")
        : string.Empty;
}
