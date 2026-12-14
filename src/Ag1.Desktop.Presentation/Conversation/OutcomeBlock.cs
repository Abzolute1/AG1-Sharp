using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// How a turn ended when it did not simply finish (v11: neutral text with a glyph, never red): stopped, cut at its token limit,
/// declined, out of requests, failed, or interrupted by the Host.
/// </summary>
public sealed partial class OutcomeBlock : TranscriptBlock
{
    internal OutcomeBlock(string turnId)
        : base(turnId, "outcome")
    {
    }

    /// <summary>What happened, in words.</summary>
    [ObservableProperty]
    public partial string Text { get; private set; } = string.Empty;

    /// <summary>Whether it is a failure rather than a stop or a limit: the glyph differs, the colour does not.</summary>
    [ObservableProperty]
    public partial bool IsFailure { get; private set; }

    /// <summary>The automation id of the line.</summary>
    public string AutomationId => $"conversation.outcome.{TurnId}";

    internal void Show(string text, bool failure)
    {
        Text = text;
        IsFailure = failure;
    }
}
