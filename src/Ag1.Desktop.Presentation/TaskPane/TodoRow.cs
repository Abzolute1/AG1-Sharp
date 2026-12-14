namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// One row of the live to-do list joined to the message box (2026-12-10): an item of the session's list, or one line that folds
/// several of them ("12 done", "5 more"). Rows are values, so that an update of the list replaces only the rows that changed.
/// </summary>
/// <param name="Kind"><see cref="Item"/>, <see cref="DoneFold"/> or <see cref="MoreFold"/>.</param>
/// <param name="Text">An item's words, which are the model's and never trusted; a fold's words, such as <c>12 done</c>.</param>
/// <param name="Status">An item's status as the Host sent it (<c>open</c>, <c>inProgress</c> or <c>done</c>); empty for a fold.</param>
/// <param name="Open">Whether a fold shows what it holds.</param>
/// <param name="AccessibleName">What a screen reader says of the row.</param>
public sealed record TodoRow(string Kind, string Text, string Status, bool Open, string AccessibleName)
{
    /// <summary>An item of the list.</summary>
    public const string Item = "item";

    /// <summary>The line that holds the finished items.</summary>
    public const string DoneFold = "done";

    /// <summary>The line that holds the pending items past the first few.</summary>
    public const string MoreFold = "more";

    /// <summary>Whether the row is an item rather than a fold.</summary>
    public bool IsItem => string.Equals(Kind, Item, StringComparison.Ordinal);

    /// <summary>Whether the row is a fold, which opens and closes on a click.</summary>
    public bool IsFold => !IsItem;

    /// <summary>The fold's automation id, under the composer's: <c>composer.todo.done</c> or <c>composer.todo.more</c>; empty for an item.</summary>
    public string FoldId => IsItem ? string.Empty : "composer.todo." + Kind;

    /// <summary>The row of <paramref name="line"/>.</summary>
    public static TodoRow Of(TodoLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new TodoRow(Item, line.Text, line.Status, Open: false, line.AccessibleName);
    }
}
