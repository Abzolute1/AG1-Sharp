using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A turn the harness started to carry a goal on (plan revision 171), where the owner's message would be: the quiet collapsible of
/// the reasoning, in its glyphs, type and brushes, one line "Goal continued, turn 3" that opens on what the harness told the model.
/// </summary>
internal sealed class ContinuedView : BlockView
{
    private const char Closed = (char)0xE76C;
    private const char Open = (char)0xE70D;

    private readonly Button _header;
    private readonly FontIcon _chevron = Ui.Glyph(Closed, 10, "Ag1SubtleForegroundBrush");
    private readonly TextBlock _line = Ui.Text("Ag1TextUi", string.Empty, "Ag1MutedForegroundBrush");
    private readonly TextBlock _text = Ui.Text("Ag1TextUi", string.Empty, "Ag1MutedForegroundBrush");
    private readonly TextBlock _cut = Ui.Text("Ag1TextCaption", PromptBlock.CutNote, "Ag1SubtleForegroundBrush");
    private readonly Border _rule;

    public ContinuedView()
    {
        var line = new Grid { ColumnSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_line, 1);
        line.Children.Add(_chevron);
        line.Children.Add(_line);
        _header = Header(line);
        _header.Padding = new Thickness(0, 4, 8, 4);

        _text.IsTextSelectionEnabled = true;
        var body = new StackPanel { Spacing = 4 };
        body.Children.Add(_text);
        body.Children.Add(_cut);
        _rule = new Border
        {
            BorderBrush = Ui.Brush("Ag1BorderBrush"),
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(12, 0, 0, 0),
            Margin = new Thickness(4, 4, 0, 0),
            Child = body,
        };
        var layout = new StackPanel();
        layout.Children.Add(_header);
        layout.Children.Add(_rule);
        Children.Add(layout);
        _header.Click += (_, _) => (Block as ContinuedBlock)?.Toggle();
    }

    protected override void Show(TranscriptBlock block)
    {
        var continued = (ContinuedBlock)block;
        _line.Text = continued.Line;
        _text.Text = continued.Text;
        _chevron.Glyph = (continued.IsExpanded ? Open : Closed).ToString();
        _rule.Visibility = continued.IsExpanded ? Visibility.Visible : Visibility.Collapsed;
        _cut.Visibility = continued.IsCut ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetAutomationId(_header, continued.AutomationId);
        AutomationProperties.SetName(_header, continued.AutomationName);
        AutomationProperties.SetAutomationId(_text, continued.AutomationId + ".text");
        AutomationProperties.SetName(_text, continued.Text);
    }
}
