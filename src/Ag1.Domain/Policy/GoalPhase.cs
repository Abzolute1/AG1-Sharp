namespace Ag1.Domain.Policy;

/// <summary>
/// The phase of the goal an action belongs to (design spec §7.3.5). Goals arrive in P4; until then an action
/// has no goal and its phase is <see cref="None"/>.
/// </summary>
public enum GoalPhase
{
    /// <summary>The action belongs to no goal.</summary>
    None = 0,

    /// <summary>The goal has been written down and not begun.</summary>
    Draft,

    /// <summary>The goal is being planned; nothing may change the workspace (SI-02).</summary>
    Planning,

    /// <summary>A plan awaits the user's answer.</summary>
    PlanSubmitted,

    /// <summary>The goal is being carried out.</summary>
    Executing,

    /// <summary>The result is being verified.</summary>
    Verifying,

    /// <summary>The completion transaction is running.</summary>
    Committing,

    /// <summary>The goal is complete.</summary>
    Completed,

    /// <summary>Completion needs the user's review.</summary>
    ReviewRequired,

    /// <summary>The goal stopped making progress and waits for the user.</summary>
    Stalled,

    /// <summary>The goal was given up.</summary>
    Abandoned,
}
