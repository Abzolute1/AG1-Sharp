namespace Ag1.Desktop.Presentation.Preview;

/// <summary>What the session's board of mockups said for the message box (2026-12-10).</summary>
/// <param name="sessionId">The session whose board it is, whose message box alone takes it.</param>
/// <param name="kind">What was said.</param>
/// <param name="text">The words: the approval to send, or a mockup's sendPrompt text; null for a point or an ask.</param>
public sealed class MockupSaidEventArgs(string sessionId, MockupSaidKind kind, string? text) : EventArgs
{
    /// <summary>The session whose board it is.</summary>
    public string SessionId { get; } = sessionId;

    /// <summary>What was said.</summary>
    public MockupSaidKind Kind { get; } = kind;

    /// <summary>The words of an approval or a sendPrompt; null otherwise.</summary>
    public string? Text { get; } = text;

    /// <summary>For a point or an ask: the mockup and version the message is about; null when the owner pointed at none.</summary>
    public MockupReference? Reference { get; init; }
}
