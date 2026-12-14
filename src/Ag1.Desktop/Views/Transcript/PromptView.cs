using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The user's message as a chat bubble (the owner, 2026-12-03: "more chat bubbly like the others", after seeing it beside three
/// other apps): right-aligned, as wide as its words up to four fifths of the column, rounded, on the control colour with no border;
/// selectable, with a copy button beside it while the pointer is over it or the keyboard is in it; the files attached to it in one
/// quiet line under its words.
/// </summary>
internal sealed class PromptView : BlockView
{
    private const double Share = 0.8;
    private const double CopyRoom = 40;
    private const double NarrowestBubble = 160;

    private readonly TextBlock _text;
    private readonly TextBlock _cut;
    private readonly TextBlock _files = Ui.Text("Ag1TextMeta");
    private readonly CopyAction _copy = new("Copy this message", "Copied this message");
    private readonly ImageRow _images = new();
    private readonly StackPanel _pasted = new() { Visibility = Visibility.Collapsed };
    private IReadOnlyList<ShownImage>? _shown;
    private IReadOnlyList<PastedPiece>? _shownPasted;

    public PromptView()
    {
        _text = Ui.Text("Ag1TextBody");
        _text.IsTextSelectionEnabled = true;
        var words = new StackPanel { Spacing = 4 };
        words.Children.Add(_text);
        words.Children.Add(_pasted);
        _files.TextWrapping = TextWrapping.Wrap;
        _files.IsTextSelectionEnabled = true;
        words.Children.Add(_files);

        var bubble = new Border
        {
            Background = Ui.Brush("Ag1ControlBrush"),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(16, 8, 16, 8),
            MaxWidth = 560,
            Child = words,
        };
        _copy.Button.VerticalAlignment = VerticalAlignment.Top;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(_copy.Button);
        row.Children.Add(bubble);

        _cut = Ui.Text("Ag1TextCaption", PromptBlock.CutNote);
        _cut.Margin = new Thickness(0, 4, 0, 0);
        _cut.HorizontalAlignment = HorizontalAlignment.Right;
        var layout = new StackPanel();
        _images.Margin = new Thickness(0, 0, 0, 6);
        _images.HorizontalAlignment = HorizontalAlignment.Right;
        _images.Visibility = Visibility.Collapsed;
        layout.Children.Add(_images);
        layout.Children.Add(row);
        layout.Children.Add(_cut);

        // A row that lays out sideways measures its children with no limit, so the bubble takes its limit from the column.
        layout.SizeChanged += (_, args) => bubble.MaxWidth = Math.Max(NarrowestBubble, (args.NewSize.Width * Share) - CopyRoom);
        Children.Add(layout);
        HoverReveal.Attach(row, _copy.Button);
    }

    protected override void Show(TranscriptBlock block)
    {
        var prompt = (PromptBlock)block;
        _text.Text = prompt.Text.TrimEnd();
        AutomationProperties.SetAutomationId(_text, prompt.AutomationId);
        AutomationProperties.SetName(_text, prompt.Text.TrimEnd());
        _cut.Visibility = prompt.IsCut ? Visibility.Visible : Visibility.Collapsed;
        _files.Text = prompt.FilesLine;
        _files.Visibility = prompt.FilesLine.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetAutomationId(_files, prompt.AutomationId + ".files");
        ToolTipService.SetToolTip(_files, prompt.Files.Count > 0 ? string.Join("\n", prompt.Files) : null);
        _copy.Bind(prompt.CopyId, () => prompt.Text);
        ShowImages(prompt);
        ShowPasted(prompt);
    }

    /// <summary>
    /// The owner's long pastes under the message's words (row D-P8-120), each one quiet row with its name and size that opens its text, as
    /// the composer showed it before it was sent; the words above are only what was typed.
    /// </summary>
    private void ShowPasted(PromptBlock prompt)
    {
        _text.Visibility = prompt.Text.Length > 0 || prompt.Pasted.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (ReferenceEquals(_shownPasted, prompt.Pasted))
        {
            return;
        }

        _shownPasted = prompt.Pasted;
        _pasted.Children.Clear();
        for (int at = 0; at < prompt.Pasted.Count; at++)
        {
            PastedPiece piece = prompt.Pasted[at];
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            line.Children.Add(Ui.Text("Ag1TextUi", piece.Name, "Ag1MutedForegroundBrush"));
            line.Children.Add(Ui.Text("Ag1TextMeta", piece.Size));
            var row = new Button
            {
                Style = Ui.Style("Ag1QuietButton"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(0, 2, 4, 2),
                Content = line,
            };
            AutomationProperties.SetAutomationId(row, prompt.AutomationId + ".pasted." + at.ToString(System.Globalization.CultureInfo.InvariantCulture));
            AutomationProperties.SetName(row, piece.AccessibleName);
            ToolTipService.SetToolTip(row, "Read it");
            row.Click += (_, _) => PastedViewer.Open(row, piece.Name, piece.Text);
            _pasted.Children.Add(row);
        }

        _pasted.Visibility = prompt.Pasted.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// The message's images above its bubble (images of 2026-12-04), each a thumbnail in a box of the size its message states, so the
    /// block's height is the same before and after the pixels come.
    /// </summary>
    private void ShowImages(PromptBlock prompt)
    {
        if (ReferenceEquals(_shown, prompt.Images))
        {
            return;
        }

        _shown = prompt.Images;
        _images.Children.Clear();
        for (int at = 0; at < prompt.Images.Count; at++)
        {
            ShownImage image = prompt.Images[at];
            (double width, double height) = image.Thumbnail;
            _images.Children.Add(Pictures.Thumbnail(Picture.Of(image), width, height, prompt.AutomationId + ".image." + at.ToString(System.Globalization.CultureInfo.InvariantCulture), image.AccessibleName));
        }

        _images.Visibility = prompt.Images.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
