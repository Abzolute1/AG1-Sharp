using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Journal;
using Ag1.Journal.Rows;

namespace Ag1.Host.Events;

/// <summary>
/// Answers <c>task.read</c> from the journal alone (plan revision 78, design notes C23): the active goal,
/// the todo list, the active notes and the focus from their projection rows (audit 2026-12-02, J3).
/// </summary>
internal sealed class TaskReader(JournalReader reader)
{
    /// <summary>The reader of <c>goal.read</c> (row D-P8-87), set by the router.</summary>
    public required GoalReader Goals { get; init; }

    /// <summary>Answers <c>task.read</c> or <c>goal.read</c>.</summary>
    public async Task<System.Text.Json.JsonElement> DispatchAsync(string method, System.Text.Json.JsonElement? body, CancellationToken cancellationToken) =>
        string.Equals(method, UiMethods.GoalRead, StringComparison.Ordinal)
            ? IpcBody.Encode(await Goals.ReadAsync(IpcBody.Decode<GoalReadBody>(body), cancellationToken).ConfigureAwait(false))
            : IpcBody.Encode(await ReadAsync(IpcBody.Decode<TaskReadBody>(body), cancellationToken).ConfigureAwait(false));

    /// <summary>The session's goal, todo list, active notes and focus.</summary>
    /// <exception cref="Ag1Exception">The session does not exist.</exception>
    public async Task<TaskBody> ReadAsync(TaskReadBody read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (await reader.FindSessionAsync(read.SessionId, cancellationToken).ConfigureAwait(false) is null)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {read.SessionId} does not exist.");
        }

        // The journal's projections answer it (audit 2026-12-02, J3): no event of the stream is read. They fold the same accepted
        // events the Kernel's CognitionRecord folds: the todo items by position, then in the order they were added; the active
        // notes in the order they were added; the last focus set.
        IReadOnlyList<TodoItemRow> todos = await reader.ListTodoItemsAsync(read.SessionId, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<TaskEntryRow> entries = await reader.ListTaskEntriesAsync(read.SessionId, cancellationToken).ConfigureAwait(false);
        FocusRow? focus = await reader.FindFocusAsync(read.SessionId, cancellationToken).ConfigureAwait(false);
        GoalRow? goal = await reader.FindActiveGoalAsync(read.SessionId, cancellationToken).ConfigureAwait(false);
        bool focused = focus is not null && (focus.Objective is not null || focus.Phase is not null || focus.Subgoal is not null || focus.NextAction is not null);
        return new TaskBody(
            [.. todos.Take(TaskLimits.MaxItems).Select(static item => new TaskTodoBody(Cut(item.Text), Camel(item.Status.ToString())))],
            [.. entries.Where(static entry => entry.Status == TaskEntryStatus.Active).Take(TaskLimits.MaxItems).Select(static entry => new TaskNoteBody(Camel(entry.Kind.ToString()), Cut(entry.Statement)))],
            goal is null ? null : new TaskGoalBody(Cut(goal.Objective), Camel(goal.Phase.ToString()), Cut(goal.Criteria)),
            focused ? new TaskFocusBody(CutOrNull(focus!.Objective), CutOrNull(focus.Phase), CutOrNull(focus.Subgoal), CutOrNull(focus.NextAction)) : null);
    }

    /// <summary>A text cut at <see cref="TaskLimits.MaxTextLength"/>, never between the halves of a surrogate pair.</summary>
    internal static string Cut(string text)
    {
        if (text.Length <= TaskLimits.MaxTextLength)
        {
            return text;
        }

        int cut = TaskLimits.MaxTextLength;
        return char.IsHighSurrogate(text[cut - 1]) ? text[..(cut - 1)] : text[..cut];
    }

    private static string? CutOrNull(string? text) => text is null ? null : Cut(text);

    private static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
