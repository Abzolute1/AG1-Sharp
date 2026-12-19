using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// Text the model wrote (v11 stage B): its Markdown in the reading style, followed as it streams, and, for an ended turn's last
/// text, the turn's actions under it, drawn while the pointer is over the answer or the keyboard is in it: an icon that copies
/// the turn's text, its speed as the help text (D5, D15).
/// </summary>
internal sealed class AnswerView : BlockView
{
    private readonly MarkdownPresenter _markdown = new();
    private readonly TextBlock _cut;
    private readonly StackPanel _actions;
    private readonly CopyAction _copy = new("Copy this answer", "Copied this answer");
    private readonly StackPanel _made = new() { Spacing = 12, Visibility = Visibility.Collapsed };
    private IReadOnlyList<AnswerPicture> _drawnMade = [];

    public AnswerView()
    {
        _cut = Ui.Text("Ag1TextCaption", AnswerBlock.CutNote);
        _actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(-4, 0, 0, -12) };
        _actions.Children.Add(_copy.Button);
        var layout = new StackPanel { Spacing = 4 };
        layout.Children.Add(_markdown.Element);
        layout.Children.Add(_made);
        layout.Children.Add(_cut);
        layout.Children.Add(_actions);
        Children.Add(layout);
        Background = Ui.Brush("Ag1TransparentBrush");
        HoverReveal.Attach(this, _actions);
    }

    protected override void Show(TranscriptBlock block)
    {
        var answer = (AnswerBlock)block;
        _markdown.Show(answer.Document, answer.AutomationPrefix, answer.Pictures);
        Made(answer);
        _cut.Visibility = answer.IsCut ? Visibility.Visible : Visibility.Collapsed;
        _actions.Visibility = answer.HasActions ? Visibility.Visible : Visibility.Collapsed;
        _copy.Bind(answer.CopyId, () => answer.CopyText);
        AutomationProperties.SetHelpText(_copy.Button, answer.Rate);
        ToolTipService.SetToolTip(_copy.Button, answer.Rate.Length > 0 ? "Copy this answer · " + answer.Rate : "Copy this answer");
    }

    protected override void Release(TranscriptBlock block) => _markdown.Release();

    /// <summary>The images the model returned itself (images out of 2026-12-05, D-P8-112), after its text, in the order they came.</summary>
    private void Made(AnswerBlock answer)
    {
        IReadOnlyList<AnswerPicture> made = answer.Pictures.ModelImages;
        if (made.SequenceEqual(_drawnMade))
        {
            return;
        }

        _drawnMade = made;
        _made.Children.Clear();
        for (int index = 0; index < made.Count; index++)
        {
            string id = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{answer.AutomationPrefix}.image{index + 1}");
            _made.Children.Add(PictureViews.WithActions(made[index], id));
        }

        _made.Visibility = made.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
