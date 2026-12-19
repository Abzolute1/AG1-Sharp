using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// How a new reasoning block starts, as the owner last left one, kept by the desktop with its other view choices: whether a finished
/// one shows its whole text (row D-P8-117; the owner, 2026-12-05: "the thinking reading window should be collapseable and uncollapsed"),
/// folded until the owner first unfolds one; and whether one that arrives shows the window of its newest lines or only its newest line
/// (row D-P8-123: "collapsing this thinking gets you to the last thinking line made"), the window until the owner first collapses one.
/// </summary>
public sealed partial class ThinkingFold : ObservableObject
{
    /// <summary>Omit all model-supplied thinking from the transcript, including live previews.</summary>
    [ObservableProperty]
    public partial bool Hidden { get; set; }

    /// <summary>Whether a new reasoning block shows its whole text once it has ended.</summary>
    [ObservableProperty]
    public partial bool Open { get; set; }

    /// <summary>Whether a new reasoning block shows the window of its newest lines while it arrives, rather than its newest line.</summary>
    [ObservableProperty]
    public partial bool Window { get; set; } = true;
}
