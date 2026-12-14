namespace Ag1.Desktop.Presentation.Shell;

/// <summary>Where the keyboard is when a shortcut's keys are pressed, as <see cref="Shortcuts.Fires"/> weighs it.</summary>
/// <param name="InTextField">Whether a text field has the focus.</param>
/// <param name="HasText">Whether that field holds text.</param>
/// <param name="Composing">Whether an input method is composing text in it.</param>
public sealed record FocusFacts(bool InTextField, bool HasText, bool Composing)
{
    /// <summary>The keyboard is on no text field.</summary>
    public static FocusFacts Elsewhere { get; } = new(InTextField: false, HasText: false, Composing: false);
}
