using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A notice at the transcript's end (v11 stage B, audit D18): what the Host refused while the conversation was being read, in
/// neutral words. The next read that succeeds takes it away.
/// </summary>
public sealed partial class NoticeBlock : TranscriptBlock
{
    internal NoticeBlock()
        : base(string.Empty, "notice")
    {
    }

    /// <summary>What happened, in words.</summary>
    [ObservableProperty]
    public partial string Text { get; internal set; } = string.Empty;

    /// <summary>The automation id of the line.</summary>
    public static string AutomationId => "conversation.notice";
}
