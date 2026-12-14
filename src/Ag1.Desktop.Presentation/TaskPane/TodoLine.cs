namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>One item of a session's todo list, as the Task tab shows it (C23). Its text is the model's and never trusted.</summary>
/// <param name="Text">What the item says.</param>
/// <param name="Status"><c>open</c>, <c>inProgress</c>, <c>done</c> or <c>cancelled</c>, as the Host sent it.</param>
public sealed record TodoLine(string Text, string Status)
{
    /// <summary>The status in words, for the item's mark and a screen reader.</summary>
    public string StatusWords => Status switch
    {
        "inProgress" => "In progress",
        "done" => "Done",
        "cancelled" => "Dropped",
        _ => "Not started",
    };

    /// <summary>Whether the item is done or dropped, so that it reads as settled.</summary>
    public bool IsSettled => Status is "done" or "cancelled";

    /// <summary>What a screen reader says for the item.</summary>
    public string AccessibleName => $"{StatusWords}: {Text}";
}
