using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;

namespace Ag1.Journal.Rows;

/// <summary>
/// A session as <c>session.list</c> shows it, read in one query for every session (audit 2026-12-02, J7): its row, when its last
/// event happened, whether a turn is open, its goal's phase, and the events its title comes from.
/// </summary>
/// <param name="SessionId">The session.</param>
/// <param name="WorkspaceId">Its workspace.</param>
/// <param name="State">Its state.</param>
/// <param name="Tainted">Whether it has taken in content from outside the workspace.</param>
/// <param name="Mode">Its own mode; null when it follows the policy's.</param>
/// <param name="LastActivityUtc">When its last event happened.</param>
/// <param name="TurnOpen">Whether a turn of it is open.</param>
/// <param name="GoalPhase">The phase of its goal; null with none.</param>
/// <param name="FirstGoal">The first <c>goal.started</c> among its first <see cref="TitleWindow"/> events; null with none.</param>
/// <param name="FirstTurn">The first <c>turn.started</c> among its first <see cref="TitleWindow"/> events; null with none.</param>
/// <param name="LatestGoalPhase">The phase of its latest goal, ended ones included (row D-P8-87); null with none.</param>
/// <param name="GoalPaused">Whether its goal is paused: by the owner, or at a limit of its budget (row D-P8-115).</param>
/// <param name="GoalAtLimit">Whether its goal is paused at a limit of its budget (row D-P8-115).</param>
public sealed record SessionListRow(
    SessionId SessionId,
    WorkspaceId WorkspaceId,
    SessionState State,
    bool Tainted,
    SessionMode? Mode,
    DateTimeOffset? LastActivityUtc,
    bool TurnOpen,
    GoalPhase? GoalPhase,
    GoalStarted? FirstGoal,
    TurnStarted? FirstTurn,
    GoalPhase? LatestGoalPhase = null,
    bool GoalPaused = false,
    bool GoalAtLimit = false)
{
    /// <summary>The first image entry, when it precedes the first text prompt in the title window.</summary>
    public SessionImageCreated? OpeningImage { get; init; }

    /// <summary>How many of a session's first events its title is looked for in.</summary>
    public const int TitleWindow = 256;
}
