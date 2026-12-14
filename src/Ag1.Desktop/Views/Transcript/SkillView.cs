using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The skills a turn reads (skills of 2026-12-10): an open book in the reasoning's quiet glyph size and brush, and one muted line beside
/// it, in the place of the reasoning's own header, so that it reads as the harness's note and never as a message.
/// </summary>
internal sealed class SkillView : BlockView
{
    /// <summary>Segoe Fluent Icons' ReadingMode: an open book.</summary>
    private const char Book = (char)0xE736;

    private readonly TextBlock _line = Ui.Text("Ag1TextUi", string.Empty, "Ag1MutedForegroundBrush");

    public SkillView()
    {
        var line = new Grid { ColumnSpacing = 8, Padding = new Thickness(0, 4, 8, 4) };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        FontIcon book = Ui.Glyph(Book, 12, "Ag1SubtleForegroundBrush");
        book.VerticalAlignment = VerticalAlignment.Center;
        _line.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(_line, 1);
        line.Children.Add(book);
        line.Children.Add(_line);
        Children.Add(line);
    }

    protected override void Show(TranscriptBlock block)
    {
        var skills = (SkillBlock)block;
        _line.Text = skills.Line;
        AutomationProperties.SetAutomationId(_line, skills.AutomationId);
        AutomationProperties.SetName(_line, skills.Line);
    }
}
