namespace Ag1.Desktop.Presentation.Shell;

/// <summary>The words of a send from the start that the opened chat did not take (<see cref="ChatStart.Returned"/>).</summary>
public sealed class ReturnedWordsEventArgs(string sessionId, string text, string? picture = null) : EventArgs
{
    /// <summary>The chat that was opened for them.</summary>
    public string SessionId { get; } = sessionId;

    /// <summary>The words, as the owner wrote them.</summary>
    public string Text { get; } = text;

    /// <summary>The picture selected for the same draft. Never restore it to another chat.</summary>
    public string? Picture { get; } = picture;
}
