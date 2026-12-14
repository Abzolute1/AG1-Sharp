using Ag1.Desktop.Presentation.Text;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// Text the model wrote, as Markdown (v11 stage B, audit D1 and D2). The same block shows it while it streams and after the
/// Host recorded it: chunks are appended to its document, and the Host's words extend it, or replace it only where they
/// differ. The last text of an ended turn carries the turn's actions: copying the turn's text, with its speed as help.
/// </summary>
public sealed partial class AnswerBlock : TranscriptBlock
{
    internal AnswerBlock(string turnId, string key)
        : base(turnId, key)
    {
    }

    /// <summary>The text as Markdown, appended to as it arrives.</summary>
    public MarkdownDocument Document { get; } = new();

    /// <summary>
    /// The start of its parts' automation ids: <c>conversation.live</c> while its turn runs, then
    /// <c>conversation.answer.{turn}.{request}</c>; each part adds its number.
    /// </summary>
    [ObservableProperty]
    public partial string AutomationPrefix { get; private set; } = "conversation.live";

    /// <summary>Whether the Host sent the text cut short.</summary>
    [ObservableProperty]
    public partial bool IsCut { get; private set; }

    /// <summary>Whether it is the turn's last text once the turn ended, which carries the turn's actions.</summary>
    [ObservableProperty]
    public partial bool HasActions { get; private set; }

    /// <summary>The turn's text, every step's, as the model wrote it, for its copy action.</summary>
    [ObservableProperty]
    public partial string CopyText { get; private set; } = string.Empty;

    /// <summary>The turn's speed, as <see cref="RateText.Of"/> says it: the copy action's help, not a line under every answer (D5).</summary>
    [ObservableProperty]
    public partial string Rate { get; private set; } = string.Empty;

    /// <summary>
    /// The pictures it shows (images out of 2026-12-05, D-P8-110): placeholders while it arrives, then what the Host kept for it.
    /// </summary>
    [ObservableProperty]
    public partial PictureShelf Pictures { get; private set; } = PictureShelf.Arriving;

    /// <summary>Said where the Host cut the text.</summary>
    public static string CutNote => "The background service sent this answer cut short: it is longer than one read carries.";

    /// <summary>The automation id of the copy action.</summary>
    public string CopyId => $"conversation.copy.{TurnId}";

    /// <summary>Appends text as it streams.</summary>
    internal void Append(string text) => Document.Append(text);

    /// <summary>Shows the Host's words: appended where they go on from what is shown, else in its place.</summary>
    internal void Show(string text, bool cut)
    {
        Document.Update(text);
        IsCut = cut;
    }

    internal void Name(string prefix) => AutomationPrefix = prefix;

    /// <summary>Shows <paramref name="pictures"/>, unless they show the same as the pictures shown.</summary>
    internal void Show(PictureShelf pictures)
    {
        if (!Pictures.Same(pictures))
        {
            Pictures = pictures;
        }
    }

    internal void Act(bool actions, string copy, string rate)
    {
        HasActions = actions;
        CopyText = actions ? copy : string.Empty;
        Rate = actions ? rate : string.Empty;
    }
}
