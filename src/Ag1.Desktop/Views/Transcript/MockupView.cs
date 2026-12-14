using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A mockup the model showed (2026-12-10), as a compact card in v11's hairline block: a picture glyph, its title, the line of its name,
/// version and size, and Show, which brings the session's board of mockups forward at that version.
/// </summary>
internal sealed class MockupView : BlockView
{
    private const char Picture = (char)0xEB9F;

    private readonly TextBlock _title = Ui.Text("Ag1TextUi", string.Empty, "Ag1ForegroundBrush");
    private readonly TextBlock _line = Ui.Text("Ag1TextCaption", string.Empty, "Ag1SubtleForegroundBrush");
    private readonly Button _show = new() { Style = Ui.Style("Ag1CompactButton"), Content = "Show", VerticalAlignment = VerticalAlignment.Center };

    public MockupView()
    {
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _line.TextTrimming = TextTrimming.CharacterEllipsis;
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(_title);
        words.Children.Add(_line);

        var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(10, 6, 6, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        FontIcon glyph = Ui.Glyph(Picture, 16, "Ag1MutedForegroundBrush");
        glyph.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(words, 1);
        Grid.SetColumn(_show, 2);
        row.Children.Add(glyph);
        row.Children.Add(words);
        row.Children.Add(_show);

        Border card = Ui.Block(row);
        card.HorizontalAlignment = HorizontalAlignment.Left;
        card.MinWidth = 280;
        card.MaxWidth = 520;
        card.Margin = new Thickness(0, 4, 0, 4);
        Children.Add(card);
        _show.Click += (_, _) => (Block as MockupBlock)?.Show();
    }

    protected override void Show(TranscriptBlock block)
    {
        var mockup = (MockupBlock)block;
        _title.Text = mockup.Title;
        _line.Text = mockup.Line;
        _show.IsEnabled = mockup.CanShow;
        AutomationProperties.SetAutomationId(this, mockup.AutomationId);
        AutomationProperties.SetName(this, mockup.AutomationName);
        AutomationProperties.SetAutomationId(_show, mockup.AutomationId + ".show");
        AutomationProperties.SetName(_show, "Show mockup " + mockup.Title);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
