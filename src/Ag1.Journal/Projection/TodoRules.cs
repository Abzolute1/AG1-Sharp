using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for the <c>todo.*</c> events (plan revision 35, design notes D3): at most
/// 50 items that are not done or cancelled, at most one in progress, and <c>Done</c> and <c>Cancelled</c> final, so
/// that no item can be flipped back and forth to look like progress.
/// </summary>
internal static class TodoRules
{
    /// <summary>The most items a session's list holds that are not done or cancelled.</summary>
    public const int MaxOpen = 50;

    /// <summary>The longest text of an item, in UTF-16 units.</summary>
    public const int MaxText = 400;

    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The todo list of");
        switch (payload)
        {
            case TodoAdded added:
                Add(added, session, context, tables);
                break;
            case TodoUpdated updated:
                Update(updated, session, context, tables);
                break;
        }
    }

    private static void Add(TodoAdded added, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (tables.TodoItems.Find(added.ItemId) is not null)
        {
            throw Reject.AlreadyExists($"Todo item {added.ItemId}");
        }

        RequireText(added.Text);
        RequirePosition(added.Position);
        if (tables.TodoItems.CountOpen(session.SessionId) >= MaxOpen)
        {
            throw new JournalException(
                ErrorCodes.ProjectionCapacity,
                $"The todo list holds {MaxOpen} items that are not done or cancelled already, the most it holds: mark finished items done or cancelled (op update) before adding more.");
        }

        tables.TodoItems.Write(new TodoItemRow(added.ItemId, session.SessionId, added.Text, TodoStatus.Open, added.Position, context.Seq, context.Seq));
    }

    private static void Update(TodoUpdated updated, SessionRow session, in EventContext context, JournalTables tables)
    {
        TodoItemRow item = tables.TodoItems.Find(updated.ItemId) is { } found && found.SessionId == session.SessionId
            ? found
            : throw new JournalException(ErrorCodes.EntityNotFound, $"Todo item {updated.ItemId} does not exist in this session: op list returns the ids of the items.");
        if (item.Status is TodoStatus.Done or TodoStatus.Cancelled)
        {
            throw Reject.Precondition($"Todo item {updated.ItemId} is {item.Status}, and a done or cancelled item stays so: add a new item (op add) for the work that remains.");
        }

        if (updated.Text is null && updated.Status is null && updated.Position is null)
        {
            throw Reject.InvalidPayload($"An update of todo item {updated.ItemId} changes at least one member.");
        }

        if (updated.Text is { } text)
        {
            RequireText(text);
        }

        if (updated.Position is { } position)
        {
            RequirePosition(position);
        }

        if (updated.Status == TodoStatus.None)
        {
            throw Reject.InvalidPayload("A todo item's status is Open, InProgress, Done or Cancelled.");
        }

        if (updated.Status == TodoStatus.InProgress && tables.TodoItems.CountInProgress(session.SessionId, updated.ItemId) > 0)
        {
            throw Reject.Precondition("Another item is in progress, and one item at most is: set that one to open or done first.");
        }

        tables.TodoItems.Write(item with
        {
            Text = updated.Text ?? item.Text,
            Status = updated.Status ?? item.Status,
            Position = updated.Position ?? item.Position,
            UpdatedSeq = context.Seq,
        });
    }

    private static void RequireText(string text)
    {
        if (text.Length is 0 or > MaxText)
        {
            throw Reject.InvalidPayload($"A todo item's text is 1 to {MaxText} UTF-16 units.");
        }
    }

    private static void RequirePosition(int position)
    {
        if (position < 0)
        {
            throw Reject.InvalidPayload("A todo item's position is 0 or more.");
        }
    }
}
