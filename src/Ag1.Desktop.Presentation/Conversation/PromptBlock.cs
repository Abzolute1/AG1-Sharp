using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The user's message, as the Host recorded it: the first block of a turn (v11: a plain full-width block). Files attached to it are not
/// part of its words: they are named in a quiet line under them (<see cref="AttachedPrompt"/>).
/// </summary>
public sealed partial class PromptBlock : TranscriptBlock
{
    internal PromptBlock(string turnId, string key = "prompt")
        : base(turnId, key)
    {
    }

    /// <inheritdoc />
    public override bool StartsTurn => string.Equals(Key, "prompt", StringComparison.Ordinal);

    /// <summary>A plain update cannot present embedded text as a pasted file, skill or attachment.</summary>
    internal void ShowUpdate(string text) => Text = text;

    /// <summary>The message.</summary>
    [ObservableProperty]
    public partial string Text { get; private set; } = string.Empty;

    /// <summary>The paths of the files attached to it, as the Host named them; none when none was.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilesLine))]
    public partial IReadOnlyList<string> Files { get; private set; } = [];

    /// <summary>The quiet line under it: "Attached: NOTES.md, notes/2026-11.md"; empty when nothing was attached.</summary>
    public string FilesLine => Files.Count == 0 ? string.Empty : "Attached: " + string.Join(", ", Files.Select(AttachedPrompt.Shown));

    /// <summary>The images attached to it (images of 2026-12-04), each a thumbnail whose box is known before its pixels come; none when none was.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ShownImage> Images { get; private set; } = [];

    /// <summary>Whether the Host sent it cut short.</summary>
    [ObservableProperty]
    public partial bool IsCut { get; private set; }

    /// <summary>Said under a message the Host cut.</summary>
    public static string CutNote => "The background service sent this message cut short: it is longer than one read carries.";

    /// <summary>The automation id of the message's text.</summary>
    public string AutomationId => StartsTurn ? $"conversation.prompt.{TurnId}" : $"conversation.update.{TurnId}.{Key}";

    /// <summary>The automation id of its copy button.</summary>
    public string CopyId => StartsTurn ? $"conversation.prompt-copy.{TurnId}" : $"conversation.update-copy.{TurnId}.{Key}";

    /// <summary>
    /// The owner's long pastes the message carries (row D-P8-120), each folded behind a quiet row that opens it; none when none was, or
    /// when the desktop no longer keeps it (<see cref="PastedTexts"/>), and then the message shows it as its words.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<PastedPiece> Pasted { get; private set; } = [];

    internal void Show(string text, bool cut, ImageReader? reader = null) => Show(text, cut, reader, PastedTexts.Shared?.Known ?? []);

    internal void Show(string text, bool cut, ImageReader? reader, IReadOnlyCollection<string> pastes)
    {
        // A skill the owner started is named by the turn's skill line, never shown as their words; a goal's statement then loses the
        // Kernel's lines at its end, which the skill's block came after (2026-12-11).
        (string words, IReadOnlyList<string> files) = AttachedPrompt.Split(InvokedSkill.OwnerWords(text));
        (string message, IReadOnlyList<PastedPiece> pasted) = PastedText.Fold(GoalStatement.Shown(words), pastes);
        if (!pasted.SequenceEqual(Pasted))
        {
            Pasted = pasted;
        }

        IReadOnlyList<ShownImage> images = AttachedPrompt.Images(text, reader);
        bool sameReader = Images.Count == 0 || ReferenceEquals(Images[0].Reader, reader);
        if (!sameReader || !images.Select(static image => image.Digest).SequenceEqual(Images.Select(static image => image.Digest)))
        {
            Images = images;
        }

        Text = message;
        if (!files.SequenceEqual(Files, StringComparer.Ordinal))
        {
            Files = files;
        }

        IsCut = cut;
    }
}
