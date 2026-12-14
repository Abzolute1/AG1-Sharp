using Ag1.Contracts.Events;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// The session's task state, focus and todo list as the Kernel knows them (design spec P4.4 contract 2; plan
/// revision 36): folded from the accepted events of the session's stream, as the rest of <see cref="SessionRecord"/>
/// is. The journal decides what is accepted; this only follows it.
/// </summary>
internal sealed class CognitionRecord
{
    private readonly Dictionary<TaskEntryId, TaskEntry> _entries = [];
    private readonly List<TaskEntryId> _entryOrder = [];
    private readonly Dictionary<TodoItemId, TodoItem> _todos = [];
    private readonly List<TodoItemId> _todoOrder = [];

    /// <summary>The session's focus; every member empty before the first <c>task.focus_set</c>.</summary>
    public TaskFocusSet Focus { get; private set; } = new();

    /// <summary>Every entry, in the order they were added.</summary>
    public IEnumerable<TaskEntry> Entries => _entryOrder.Select(id => _entries[id]);

    /// <summary>Every todo item, by position and then in the order they were added.</summary>
    public IEnumerable<TodoItem> Todos => _todoOrder.Select(id => _todos[id]).OrderBy(static item => item.Position);

    public TaskEntry? Entry(TaskEntryId id) => _entries.GetValueOrDefault(id);

    public TodoItem? Todo(TodoItemId id) => _todos.GetValueOrDefault(id);

    /// <summary>How many todo items the session has created, done and cancelled ones included: the number of the last.</summary>
    public int TodoCount => _todoOrder.Count;

    /// <summary>The position after the last item: where an item added without a position goes.</summary>
    public int NextPosition => _todos.Count == 0 ? 0 : _todos.Values.Max(static item => item.Position) + 1;

    /// <summary>Applies one accepted event of the task-state or todo families; any other is ignored.</summary>
    public void Apply(EventPayload payload)
    {
        switch (payload)
        {
            case TaskAdded added:
                _entries[added.EntryId] = new TaskEntry(added.EntryId, added.Kind, added.Statement, added.Confidence, added.Reason, added.Sources, TaskEntryStatus.Active, SupersededBy: null);
                _entryOrder.Add(added.EntryId);
                break;
            case TaskUpdated updated when _entries.TryGetValue(updated.EntryId, out TaskEntry? entry):
                _entries[updated.EntryId] = entry with
                {
                    Statement = updated.Statement ?? entry.Statement,
                    Confidence = updated.Confidence ?? entry.Confidence,
                    Reason = updated.Reason ?? entry.Reason,
                    Sources = updated.Sources ?? entry.Sources,
                };
                break;
            case TaskResolved resolved when _entries.TryGetValue(resolved.EntryId, out TaskEntry? entry):
                _entries[resolved.EntryId] = entry with { Status = TaskEntryStatus.Resolved };
                break;
            case TaskSuperseded superseded when _entries.TryGetValue(superseded.EntryId, out TaskEntry? entry):
                _entries[superseded.EntryId] = entry with { Status = TaskEntryStatus.Superseded, SupersededBy = superseded.By };
                break;
            case TaskFocusSet focus:
                Focus = focus;
                break;
            case TodoAdded added:
                // Its number is its place in the order the items were created, which the stream gives again on every replay.
                _todos[added.ItemId] = new TodoItem(added.ItemId, added.Text, TodoStatus.Open, added.Position, _todoOrder.Count + 1, added.Step);
                _todoOrder.Add(added.ItemId);
                break;
            case TodoUpdated updated when _todos.TryGetValue(updated.ItemId, out TodoItem? item):
                _todos[updated.ItemId] = item with
                {
                    Text = updated.Text ?? item.Text,
                    Status = updated.Status ?? item.Status,
                    Position = updated.Position ?? item.Position,
                };
                break;
        }
    }
}
