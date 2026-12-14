using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A quiet line with a glyph (v11: failures are neutral text, never red): how a turn ended when it did not simply finish, or a
/// notice at the transcript's end. The glyph tells a failure from a stop; the colour never does.
/// </summary>
internal sealed class LineView : BlockView
{
    private const char FailGlyph = (char)0xE7BA;
    private const char InfoGlyph = (char)0xE946;

    private readonly FontIcon _glyph = Ui.Glyph(InfoGlyph, 12, "Ag1SubtleForegroundBrush");
    private readonly TextBlock _text = Ui.Text("Ag1TextUi", string.Empty, "Ag1MutedForegroundBrush");

    public LineView()
    {
        ColumnSpacing = 8;
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _glyph.VerticalAlignment = VerticalAlignment.Top;
        _glyph.Margin = new Thickness(0, 4, 0, 0);
        _text.IsTextSelectionEnabled = true;
        Grid.SetColumn(_text, 1);
        Children.Add(_glyph);
        Children.Add(_text);
    }

    protected override void Show(TranscriptBlock block)
    {
        (string text, char glyph, string id) = block switch
        {
            OutcomeBlock outcome => (outcome.Text, outcome.IsFailure ? FailGlyph : InfoGlyph, outcome.AutomationId),
            NoticeBlock notice => (notice.Text, InfoGlyph, NoticeBlock.AutomationId),
            _ => (string.Empty, InfoGlyph, string.Empty),
        };
        _glyph.Glyph = glyph.ToString();
        _text.Text = text;
        AutomationProperties.SetAutomationId(_text, id);
        AutomationProperties.SetName(_text, text);
    }
}
