namespace Ag1.Desktop.Presentation.Shell;

/// <summary>One thing the desktop says outside its window (C37).</summary>
/// <param name="Key">What makes it the same notice, so that it is said once.</param>
/// <param name="SessionId">The session it is about, which activating it opens; null for a question of the Host's own.</param>
/// <param name="Title">The session's name, or the app's.</param>
/// <param name="Text">What happened, in the desktop's words.</param>
/// <param name="IsApproval">Whether it is about a waiting question.</param>
public sealed record Notice(string Key, string? SessionId, string Title, string Text, bool IsApproval);
