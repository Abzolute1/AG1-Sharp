using System.Globalization;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A plan typeset as a section of the transcript (v11's plan mockup): between two hairlines, with no box and no buttons, its
/// "PLAN" label, its title and its count of steps; its steps numbered in the code font; and the risks and checks it names
/// under them. Whether it waits for the owner is the waiting strip's, another part's.
/// </summary>
internal sealed class PlanView : BlockView
{
    private readonly TextBlock _title = Ui.Text("Ag1TextTitle");
    private readonly TextBlock _count = Ui.Text("Ag1TextMeta");
    private readonly StackPanel _steps = new() { Spacing = 6 };
    private readonly StackPanel _notes = new() { Spacing = 4 };

    public PlanView()
    {
        ReadingType.TitleOf(_title);
        TextBlock label = Ui.Text("Ag1TextLabel", "PLAN");
        AutomationProperties.SetName(label, "Plan");
        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (FrameworkElement part in (FrameworkElement[])[label, _title, _count])
        {
            part.VerticalAlignment = VerticalAlignment.Center;
        }

        Grid.SetColumn(_title, 1);
        Grid.SetColumn(_count, 2);
        header.Children.Add(label);
        header.Children.Add(_title);
        header.Children.Add(_count);

        var layout = new StackPanel { Spacing = 12 };
        layout.Children.Add(header);
        layout.Children.Add(_steps);
        layout.Children.Add(_notes);
        Children.Add(new Border
        {
            BorderBrush = Ui.Brush("Ag1BorderBrush"),
            BorderThickness = new Thickness(0, 1, 0, 1),
            Padding = new Thickness(0, 12, 0, 16),
            Child = layout,
        });
    }

    protected override void Show(TranscriptBlock block)
    {
        var plan = (PlanBlock)block;
        _title.Text = plan.Title;
        _count.Text = plan.StepCount;
        AutomationProperties.SetAutomationId(this, plan.AutomationId);
        AutomationProperties.SetName(this, plan.AutomationName);
        _steps.Children.Clear();
        for (int index = 0; index < plan.Steps.Count; index++)
        {
            _steps.Children.Add(Step(index + 1, plan.Steps[index]));
        }

        _notes.Children.Clear();
        foreach (string risk in plan.Risks)
        {
            _notes.Children.Add(Note("Risk", risk));
        }

        foreach (string check in plan.Checks)
        {
            _notes.Children.Add(Note("Check", check));
        }

        _notes.Visibility = _notes.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private static Grid Step(int number, IReadOnlyList<MarkdownRun> runs)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var mark = new TextBlock { Style = Ui.Style("Ag1TextCodeSmall"), Text = number.ToString(CultureInfo.CurrentCulture), Foreground = Ui.Brush("Ag1SubtleForegroundBrush") };
        Ui.Literal(mark);
        mark.LineHeight = 24;
        mark.IsTextSelectionEnabled = false;
        TextBlock text = Ui.Text("Ag1TextBody");
        foreach (MarkdownRun run in runs)
        {
            foreach (Microsoft.UI.Xaml.Documents.Inline inline in InlineText.Of(run, text, linkId: null))
            {
                text.Inlines.Add(inline);
            }
        }

        AutomationProperties.SetName(text, string.Create(CultureInfo.CurrentCulture, $"{number}. {string.Concat(runs.Select(static run => run.Text))}"));
        Grid.SetColumn(text, 1);
        row.Children.Add(mark);
        row.Children.Add(text);
        return row;
    }

    private static Grid Note(string word, string text)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        TextBlock label = Ui.Text("Ag1TextUi", word, "Ag1SubtleForegroundBrush");
        TextBlock said = Ui.Text("Ag1TextUi", text, "Ag1SoftForegroundBrush");
        Grid.SetColumn(label, 1);
        Grid.SetColumn(said, 2);
        row.Children.Add(label);
        row.Children.Add(said);
        return row;
    }
}
