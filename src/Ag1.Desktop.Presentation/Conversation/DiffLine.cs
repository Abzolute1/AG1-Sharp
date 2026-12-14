namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>One line of a change's diff: added, removed, or the gap between two edits.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Text">The line as written, without its line break.</param>
public sealed record DiffLine(DiffLineKind Kind, string Text)
{
    /// <summary>Its sign: <c>+</c>, a true minus, or nothing for a gap.</summary>
    public string Sign => Kind switch
    {
        DiffLineKind.Added => "+",
        DiffLineKind.Removed => "−",
        _ => string.Empty,
    };
}
