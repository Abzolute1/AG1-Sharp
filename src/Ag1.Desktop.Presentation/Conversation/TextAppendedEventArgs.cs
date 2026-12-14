namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>What changed in a block's plain text: a chunk appended, or, when <see cref="Appended"/> is null, the whole text.</summary>
/// <param name="appended">The chunk appended, or null when the text was replaced.</param>
public sealed class TextAppendedEventArgs(string? appended) : EventArgs
{
    /// <summary>The chunk appended; null when the text was replaced.</summary>
    public string? Appended { get; } = appended;
}
