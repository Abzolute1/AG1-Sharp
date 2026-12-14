namespace Ag1.Desktop.Presentation.Preview;

/// <summary>What the session's board of mockups said for the message box (2026-12-10).</summary>
public enum MockupSaidKind
{
    /// <summary>The owner pointed at a mockup, or at the empty board: the message is about it, or about none.</summary>
    Point,

    /// <summary>The owner asked for changes to a mockup: the message is about it, and the message box takes the keyboard.</summary>
    Ask,

    /// <summary>The owner approved a mockup: sent at once when the chat can take a message, else put in the message box.</summary>
    Approve,

    /// <summary>A mockup called sendPrompt: its words go in the message box, never sent.</summary>
    Prompt,

    /// <summary>The owner pressed Save on a mockup: the app asks where to keep the version its reference names, as a page or a picture.</summary>
    Keep,
}
