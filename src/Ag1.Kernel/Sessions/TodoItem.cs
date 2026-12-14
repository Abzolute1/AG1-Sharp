using Ag1.Contracts.Events;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Sessions;

/// <summary>One todo item as the Kernel knows it (P4.4 contract 2).</summary>
/// <param name="Id">The item.</param>
/// <param name="Text">What is to be done.</param>
/// <param name="Status">Open, in progress, done or cancelled.</param>
/// <param name="Position">Its place in the list.</param>
/// <param name="Number">
/// Its place among the session's items in the order they were created, from 1 (2026-12-10): the short id <c>t1</c>, <c>t2</c>, ... the
/// model sees and uses (<see cref="TodoNumbers"/>). Derived from the order of the creation events, never stored, so a replay gives it
/// again; an item done or cancelled keeps it, and no number is used twice.
/// </param>
/// <param name="Step">The step of the goal's accepted plan the item stands for (2026-12-10); null for any other item.</param>
internal sealed record TodoItem(TodoItemId Id, string Text, TodoStatus Status, int Position, int Number, string? Step = null);
