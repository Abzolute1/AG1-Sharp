using Ag1.Contracts.Events;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// The todo list, the task notes and the focus of a session as the Kernel folds them from its events (plan revision 78,
/// design notes C23): the Kernel's own <see cref="CognitionRecord"/>, read and never changed, so that
/// a reader outside the Kernel never folds the events a second way.
/// </summary>
public static class CognitionView
{
    /// <summary>What the events of one session's stream say, in their order.</summary>
    public static CognitionSnapshot Read(IEnumerable<EventPayload> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var record = new CognitionRecord();
        foreach (EventPayload payload in events)
        {
            record.Apply(payload);
        }

        return new CognitionSnapshot(
            [.. record.Todos.Select(static item => new TodoView(item.Id, item.Text, item.Status))],
            [.. record.Entries.Where(static entry => entry.Status == TaskEntryStatus.Active).Select(static entry => new NoteView(entry.Kind, entry.Statement))],
            record.Focus);
    }
}
