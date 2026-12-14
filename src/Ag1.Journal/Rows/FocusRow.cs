using Ag1.Domain.Ids;

namespace Ag1.Journal.Rows;

/// <summary>A session's task-state focus, kept in six columns of <c>sessions</c> (P4.4 contract 2, schema 6).</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Objective">The objective.</param>
/// <param name="Phase">The current phase, in the model's words.</param>
/// <param name="Subgoal">The current subgoal.</param>
/// <param name="NextAction">The next action.</param>
/// <param name="BlockerId">The FAILURE entry that blocks the work.</param>
/// <param name="CheckpointId">The verified RESULT entry the work has reached.</param>
public sealed record FocusRow(
    SessionId SessionId,
    string? Objective,
    string? Phase,
    string? Subgoal,
    string? NextAction,
    TaskEntryId? BlockerId,
    TaskEntryId? CheckpointId);
