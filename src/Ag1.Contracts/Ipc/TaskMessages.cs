using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// <c>task.read</c> (plan revision 78, row D-P6-08; design notes C23): a session's goal, todo list,
/// active task notes and focus. Read-only, and open to <c>automation</c>.
/// </summary>
/// <param name="SessionId">The session.</param>
public sealed record TaskReadBody(SessionId SessionId);

/// <summary>The response of <c>task.read</c>. Every text is the model's and never trusted.</summary>
/// <param name="Todos">The todo list in its order, at most <see cref="TaskLimits.MaxItems"/> items.</param>
/// <param name="Notes">The active task notes, at most <see cref="TaskLimits.MaxItems"/>.</param>
/// <param name="Goal">The session's active goal; absent when it has none.</param>
/// <param name="Focus">The focus last set; absent when none was.</param>
public sealed record TaskBody(IReadOnlyList<TaskTodoBody> Todos, IReadOnlyList<TaskNoteBody> Notes, TaskGoalBody? Goal = null, TaskFocusBody? Focus = null);

/// <summary>A session's active goal.</summary>
/// <param name="Objective">What it is to achieve.</param>
/// <param name="Phase">Its phase in camel case, for example <c>executing</c> or <c>reviewRequired</c>.</param>
/// <param name="Criteria">How it is judged done, as recorded.</param>
public sealed record TaskGoalBody(string Objective, string Phase, string Criteria);

/// <summary>One item of the todo list.</summary>
/// <param name="Text">Its text.</param>
/// <param name="Status"><c>open</c>, <c>inProgress</c>, <c>done</c> or <c>cancelled</c>.</param>
public sealed record TaskTodoBody(string Text, string Status);

/// <summary>One active task note.</summary>
/// <param name="Kind">Its kind in camel case, for example <c>decision</c>.</param>
/// <param name="Statement">What it says.</param>
public sealed record TaskNoteBody(string Kind, string Statement);

/// <summary>The focus last set.</summary>
/// <param name="Objective">The objective it names, if any.</param>
/// <param name="Phase">The phase it names, if any.</param>
/// <param name="Subgoal">The subgoal it names, if any.</param>
/// <param name="NextAction">The next action it names, if any.</param>
public sealed record TaskFocusBody(string? Objective = null, string? Phase = null, string? Subgoal = null, string? NextAction = null);

/// <summary>The bounds of <c>task.read</c>.</summary>
public static class TaskLimits
{
    /// <summary>The most characters of one text.</summary>
    public const int MaxTextLength = 1_024;

    /// <summary>The most items of one list.</summary>
    public const int MaxItems = 200;
}
