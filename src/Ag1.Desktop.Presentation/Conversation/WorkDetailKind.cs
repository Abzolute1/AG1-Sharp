namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>What a row of the work list shows when it is opened.</summary>
public enum WorkDetailKind
{
    /// <summary>Words only: why it did not finish, or what it was asked.</summary>
    Words,

    /// <summary>A command, a pattern or the arguments, in the code font.</summary>
    Code,

    /// <summary>A file's change: the lines removed and added.</summary>
    Diff,

    /// <summary>The web pages a web call read.</summary>
    Sources,
}
