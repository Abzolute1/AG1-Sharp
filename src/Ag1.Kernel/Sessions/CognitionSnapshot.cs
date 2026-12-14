using Ag1.Contracts.Events;

namespace Ag1.Kernel.Sessions;

/// <summary>A session's todo list, its active task notes and its focus.</summary>
/// <param name="Todos">The todo list in its order.</param>
/// <param name="Notes">The task notes that are neither resolved nor superseded, in the order they were added.</param>
/// <param name="Focus">The focus last set; empty when none was.</param>
public sealed record CognitionSnapshot(IReadOnlyList<TodoView> Todos, IReadOnlyList<NoteView> Notes, TaskFocusSet Focus);
