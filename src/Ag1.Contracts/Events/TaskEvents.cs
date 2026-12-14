using Ag1.Domain.Ids;

namespace Ag1.Contracts.Events;

// Journal schema 6 (design spec P4.4 contracts 2 and 3; plan revision 35, design notes D2 and D3):
// a session's task state, its focus and its todo list, on the session's stream. References are given as text,
// in the forms of contract 3, and are validated before an event is built.

/// <summary>The kind of a task-state entry (contract 2).</summary>
public enum TaskEntryKind
{
    /// <summary>Never a kind; the value of an unset field.</summary>
    None = 0,

    /// <summary>Something known to be true; needs a source.</summary>
    Fact,

    /// <summary>Something seen; needs a source.</summary>
    Observation,

    /// <summary>Something supposed, to be tested.</summary>
    Hypothesis,

    /// <summary>A choice made.</summary>
    Decision,

    /// <summary>A limit the work must keep; needs a source.</summary>
    Constraint,

    /// <summary>Something taken as given without proof.</summary>
    Assumption,

    /// <summary>An outcome reached; needs a source.</summary>
    Result,

    /// <summary>Something that went wrong; needs a source.</summary>
    Failure,
}

/// <summary>How sure the model is of an entry.</summary>
public enum Confidence
{
    /// <summary>Never a confidence; the value of an unset field.</summary>
    None = 0,

    /// <summary>Low.</summary>
    Low,

    /// <summary>Medium.</summary>
    Medium,

    /// <summary>High.</summary>
    High,
}

/// <summary>Where a todo item stands. <c>Done</c> and <c>Cancelled</c> are final.</summary>
public enum TodoStatus
{
    /// <summary>Never a status; the value of an unset field.</summary>
    None = 0,

    /// <summary>Not begun.</summary>
    Open,

    /// <summary>Being worked on; one item at most.</summary>
    InProgress,

    /// <summary>Finished.</summary>
    Done,

    /// <summary>Given up.</summary>
    Cancelled,
}

/// <summary><c>task.added</c>: an entry joins the session's task state, active.</summary>
/// <param name="EntryId">The entry.</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Statement">What it says, at most 600 UTF-16 units.</param>
/// <param name="Sources">Its references, at most 10.</param>
/// <param name="Confidence">How sure the model is, when it says.</param>
/// <param name="Reason">Why, when the model says.</param>
public sealed record TaskAdded(
    TaskEntryId EntryId,
    TaskEntryKind Kind,
    string Statement,
    IReadOnlyList<string> Sources,
    Confidence? Confidence = null,
    string? Reason = null) : EventPayload
{
    /// <summary>Value equality, including the sources one by one.</summary>
    public bool Equals(TaskAdded? other) =>
        other is not null
        && EntryId == other.EntryId
        && Kind == other.Kind
        && string.Equals(Statement, other.Statement, StringComparison.Ordinal)
        && Same.Items(Sources, other.Sources)
        && Confidence == other.Confidence
        && string.Equals(Reason, other.Reason, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(EntryId, Kind, Sources.Count);
}

/// <summary><c>task.updated</c>: an active entry changes; an absent member keeps its value.</summary>
/// <param name="EntryId">The entry.</param>
/// <param name="Statement">The new statement.</param>
/// <param name="Confidence">The new confidence.</param>
/// <param name="Reason">The new reason.</param>
/// <param name="Sources">The new references, in place of the old ones.</param>
public sealed record TaskUpdated(
    TaskEntryId EntryId,
    string? Statement = null,
    Confidence? Confidence = null,
    string? Reason = null,
    IReadOnlyList<string>? Sources = null) : EventPayload
{
    /// <summary>Value equality, including the sources one by one.</summary>
    public bool Equals(TaskUpdated? other) =>
        other is not null
        && EntryId == other.EntryId
        && string.Equals(Statement, other.Statement, StringComparison.Ordinal)
        && Confidence == other.Confidence
        && string.Equals(Reason, other.Reason, StringComparison.Ordinal)
        && Same.Items(Sources, other.Sources);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(EntryId, Sources?.Count);
}

/// <summary><c>task.resolved</c>: an active entry is settled.</summary>
/// <param name="EntryId">The entry.</param>
public sealed record TaskResolved(TaskEntryId EntryId) : EventPayload;

/// <summary><c>task.superseded</c>: an active entry is replaced by another active entry.</summary>
/// <param name="EntryId">The entry replaced.</param>
/// <param name="By">The entry that replaces it.</param>
public sealed record TaskSuperseded(TaskEntryId EntryId, TaskEntryId By) : EventPayload;

/// <summary><c>task.focus_set</c>: the session's focus, stated whole; an absent member is empty from now on.</summary>
/// <param name="Objective">The objective.</param>
/// <param name="Phase">The current phase, in the model's words.</param>
/// <param name="Subgoal">The current subgoal.</param>
/// <param name="NextAction">The next action.</param>
/// <param name="BlockerId">An active FAILURE entry that blocks the work.</param>
/// <param name="CheckpointId">An active RESULT entry with a <c>verify:</c> source whose receipt passed.</param>
public sealed record TaskFocusSet(
    string? Objective = null,
    string? Phase = null,
    string? Subgoal = null,
    string? NextAction = null,
    TaskEntryId? BlockerId = null,
    TaskEntryId? CheckpointId = null) : EventPayload;

/// <summary><c>todo.added</c>: an item joins the session's todo list, <c>Open</c>.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Text">What is to be done, at most 400 UTF-16 units.</param>
/// <param name="Position">Its place in the list.</param>
/// <param name="Step">The step of the goal's accepted plan the item stands for (journal schema 16); null for any other item.</param>
public sealed record TodoAdded(TodoItemId ItemId, string Text, int Position, string? Step = null) : EventPayload;

/// <summary><c>todo.updated</c>: an item changes; an absent member keeps its value.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Text">The new text.</param>
/// <param name="Status">The new status.</param>
/// <param name="Position">The new place.</param>
public sealed record TodoUpdated(TodoItemId ItemId, string? Text = null, TodoStatus? Status = null, int? Position = null) : EventPayload;
