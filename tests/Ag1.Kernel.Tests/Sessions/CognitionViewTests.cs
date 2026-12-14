using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Sessions;
using Ag1.Testing;

namespace Ag1.Kernel.Tests.Sessions;

/// <summary>
/// The Kernel's fold of a session's todo list, notes and focus, as readers outside it see it (plan revision 78,
/// design notes C23): the same <see cref="CognitionRecord"/>, read and never changed.
/// </summary>
public sealed class CognitionViewTests
{
    [Fact]
    public void The_view_is_the_kernels_fold_its_todos_in_their_order_and_only_active_notes()
    {
        var ids = new SequentialIdSource();
        TodoItemId first = TodoItemId.New(ids), second = TodoItemId.New(ids);
        TaskEntryId kept = TaskEntryId.New(ids), resolved = TaskEntryId.New(ids), superseded = TaskEntryId.New(ids), by = TaskEntryId.New(ids);

        CognitionSnapshot view = CognitionView.Read(
        [
            new TodoAdded(second, "Write.", 1),
            new TodoAdded(first, "Read.", 0),
            new TodoUpdated(first, Status: TodoStatus.Done),
            new TaskAdded(kept, TaskEntryKind.Decision, "Use five lines.", []),
            new TaskAdded(resolved, TaskEntryKind.Hypothesis, "It is stale.", []),
            new TaskAdded(superseded, TaskEntryKind.Assumption, "Old.", []),
            new TaskAdded(by, TaskEntryKind.Assumption, "New.", []),
            new TaskResolved(resolved),
            new TaskSuperseded(superseded, by),
            new TaskFocusSet(Objective: "Summarise"),
        ]);

        Assert.Equal([("Read.", TodoStatus.Done), ("Write.", TodoStatus.Open)], view.Todos.Select(static item => (item.Text, item.Status)));
        Assert.Equal([(TaskEntryKind.Decision, "Use five lines."), (TaskEntryKind.Assumption, "New.")], view.Notes.Select(static note => (note.Kind, note.Statement)));
        Assert.Equal("Summarise", view.Focus.Objective);
        Assert.Empty(CognitionView.Read([]).Todos);
    }
}
