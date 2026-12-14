using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The <c>todo.*</c> rules of plan revision 35 (schema 6 D3): bounded text, at most 50 items that are not done or
/// cancelled, at most one in progress, and done and cancelled final, so no item can be flipped back and forth to
/// look like progress. Every refusal leaves the journal as it was.
/// </summary>
public sealed class TodoProjectionTests : OpenJournalTest
{
    private const int OpenLimit = 50;

    [Fact]
    public async Task An_item_is_added_open_and_changes_text_place_and_status()
    {
        TodoItemId item = TodoItemId.New(Journal.Ids);

        AppendReceipt added = await Session.AppendAsync(new TodoAdded(item, "Write the test", 1));
        await Session.AppendAsync(new TodoUpdated(item, Status: TodoStatus.InProgress));
        AppendReceipt last = await Session.AppendAsync(new TodoUpdated(item, Text: "Write the failing test", Position: 0));

        Assert.Equal(
            new TodoItemRow(item, Session.SessionId, "Write the failing test", TodoStatus.InProgress, 0, added.FirstSeq, last.FirstSeq),
            Assert.Single(await ItemsAsync()));
        JournalAssert.Valid(Journal);
    }

    [Theory]
    [InlineData(TodoStatus.Done)]
    [InlineData(TodoStatus.Cancelled)]
    public async Task A_done_or_cancelled_item_is_final(TodoStatus final)
    {
        TodoItemId item = TodoItemId.New(Journal.Ids);
        await Session.AppendAsync(new TodoAdded(item, "Write the test", 1), new TodoUpdated(item, Status: final));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new TodoUpdated(item, Status: TodoStatus.Open));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TodoUpdated(item, Text: "Again"));
        Assert.Equal(final, Assert.Single(await ItemsAsync()).Status);
    }

    [Fact]
    public async Task At_most_one_item_is_in_progress()
    {
        TodoItemId first = TodoItemId.New(Journal.Ids);
        TodoItemId second = TodoItemId.New(Journal.Ids);
        await Session.AppendAsync(new TodoAdded(first, "One", 1), new TodoAdded(second, "Two", 2), new TodoUpdated(first, Status: TodoStatus.InProgress));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new TodoUpdated(second, Status: TodoStatus.InProgress));
        await Session.AppendAsync(new TodoUpdated(first, Status: TodoStatus.InProgress));
        await Session.AppendAsync(new TodoUpdated(first, Status: TodoStatus.Open), new TodoUpdated(second, Status: TodoStatus.InProgress));
    }

    [Fact]
    public async Task An_item_outside_the_limits_or_an_empty_update_is_refused()
    {
        TodoItemId item = TodoItemId.New(Journal.Ids);

        await RejectedAsync(ErrorCodes.PayloadInvalid, new TodoAdded(item, string.Empty, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TodoAdded(item, new string('x', 401), 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TodoAdded(item, "Fine", -1));
        await Session.AppendAsync(new TodoAdded(item, new string('x', 400), 0));
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, new TodoAdded(item, "Again", 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TodoUpdated(item));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TodoUpdated(item, Text: string.Empty));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TodoUpdated(item, Position: -1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TodoUpdated(item, Status: TodoStatus.None));
    }

    [Fact]
    public async Task The_fifty_first_open_item_is_refused_and_a_closed_item_does_not_count()
    {
        var items = new List<TodoItemId>();
        for (int index = 0; index < OpenLimit; index++)
        {
            TodoItemId item = TodoItemId.New(Journal.Ids);
            items.Add(item);
            await Session.AppendAsync(new TodoAdded(item, $"Item {index}", index));
        }

        Ag1Exception full = await RejectedAsync(ErrorCodes.ProjectionCapacity, new TodoAdded(TodoItemId.New(Journal.Ids), "Too many", 99));
        Assert.Equal(ErrorClass.Capacity, full.Class);

        await Session.AppendAsync(new TodoUpdated(items[0], Status: TodoStatus.Done));
        await Session.AppendAsync(new TodoAdded(TodoItemId.New(Journal.Ids), "Room again", 99));
    }

    [Fact]
    public async Task An_item_is_changed_only_on_its_own_sessions_list_and_only_while_the_session_is_active()
    {
        TodoItemId item = TodoItemId.New(Journal.Ids);
        await Session.AppendAsync(new TodoAdded(item, "Mine", 1));
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);

        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => other.AppendAsync(new TodoUpdated(item, Status: TodoStatus.Done)));
        await RejectedAsync(ErrorCodes.EntityNotFound, new TodoUpdated(TodoItemId.New(Journal.Ids), Status: TodoStatus.Done));
        await Session.AppendAsync(new SessionClosed());
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TodoUpdated(item, Status: TodoStatus.Done));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TodoAdded(TodoItemId.New(Journal.Ids), "Late", 2));
    }

    private async Task<IReadOnlyList<TodoItemRow>> ItemsAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListTodoItemsAsync(Session.SessionId, Ct);
    }
}
