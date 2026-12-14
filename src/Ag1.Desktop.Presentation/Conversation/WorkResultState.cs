namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>Where an opened row stands with what its step gave (<c>conversation.result</c>).</summary>
public enum WorkResultState
{
    /// <summary>Not read: the row is closed, the step gave nothing to read, or it still runs.</summary>
    None,

    /// <summary>Being read from the background service.</summary>
    Loading,

    /// <summary>Read, and shown.</summary>
    Shown,

    /// <summary>It could not be read; the row says why, and opening it again tries again.</summary>
    Failed,
}
