namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>A paste the transcript folds behind a quiet row in the owner's message (row D-P8-120).</summary>
/// <param name="Name">"Pasted text", "Pasted text 2", ….</param>
/// <param name="Text">What was pasted.</param>
public sealed record PastedPiece(string Name, string Text)
{
    /// <summary>Its size in the quiet type.</summary>
    public string Size => PastedText.Size(Text);

    /// <summary>What a screen reader says of its row.</summary>
    public string AccessibleName => Name + ", " + Size + ". Open to read it";
}
