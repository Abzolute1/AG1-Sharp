namespace Ag1.Desktop.Presentation.Preview;

/// <summary>The owner pointed at a mockup on the board, or at none (plan revision 184, row D-P8-107).</summary>
/// <param name="path">The file's path in the session's folder, with <c>/</c>, such as <c>mockups/home.html</c>; null for none.</param>
/// <param name="sessionId">The session whose board it is, whose message box alone names it.</param>
public sealed class PickedEventArgs(string? path, string sessionId) : EventArgs
{
    /// <summary>The file's path in the session's folder, with <c>/</c>; null when the owner pointed at no mockup.</summary>
    public string? Path { get; } = path;

    /// <summary>The session whose board it is.</summary>
    public string SessionId { get; } = sessionId;
}
