using Ag1.Contracts.Events;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Sessions;

/// <summary>One item of the todo list.</summary>
/// <param name="Id">The item.</param>
/// <param name="Text">Its text, the model's.</param>
/// <param name="Status">Its status.</param>
public sealed record TodoView(TodoItemId Id, string Text, TodoStatus Status);
