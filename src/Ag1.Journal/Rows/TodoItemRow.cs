using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>todo_items</c> projection (schema 6, plan revision 35 D3).</summary>
/// <param name="ItemId">The item.</param>
/// <param name="SessionId">The session whose list it is on.</param>
/// <param name="Text">What is to be done.</param>
/// <param name="Status">Where it stands.</param>
/// <param name="Position">Its place in the list.</param>
/// <param name="CreatedSeq">The sequence number of its <c>todo.added</c>.</param>
/// <param name="UpdatedSeq">The sequence number of its last change.</param>
public sealed record TodoItemRow(TodoItemId ItemId, SessionId SessionId, string Text, TodoStatus Status, int Position, Seq CreatedSeq, Seq UpdatedSeq);
