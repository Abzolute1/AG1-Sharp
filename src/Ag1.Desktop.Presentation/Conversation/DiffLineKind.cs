namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>What a line of a change's diff is.</summary>
public enum DiffLineKind
{
    /// <summary>A line the change added.</summary>
    Added,

    /// <summary>A line the change removed.</summary>
    Removed,

    /// <summary>The space between two edits of one file, or unchanged lines folded away; its text says how many when it knows.</summary>
    Gap,

    /// <summary>A line the edit kept as it was, shown around a change.</summary>
    Unchanged,

    /// <summary>A line in words about the change, such as what a whole rewrite replaced.</summary>
    Note,
}
