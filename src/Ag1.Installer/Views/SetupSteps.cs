using Ag1.Cli.Setup;
using Ag1.Setup;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Installer.Views;

/// <summary>Renders setup progress. Hidden and active steps use the theme of the window displaying them.</summary>
internal sealed class SetupSteps
{
    private readonly Panel _panel;
    private readonly SetupWindowModel _model;
    private readonly List<(StepRow Row, Grid Line, StepMark Mark, TextBlock Title, TextBlock Detail)> _rows = [];
    private readonly Microsoft.UI.Xaml.Shapes.Rectangle _copyFill = new() { HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly Grid _copyTrack = new() { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1), Visibility = Visibility.Collapsed };

    public SetupSteps(Panel panel, SetupWindowModel model)
    {
        _panel = panel;
        _model = model;
        BuildSteps();
        panel.ActualThemeChanged += (_, _) => RefreshSteps();
        panel.Loaded += (_, _) => RefreshSteps();
    }

    public void Fit(bool compact)
    {
        foreach (var entry in _rows)
        {
            entry.Line.Height = compact ? 28 : 32;
        }
    }

    public void UpdateCopy() => _copyFill.Width = Math.Max(0, _copyTrack.ActualWidth * _model.CopiedShare);

    private void BuildSteps()
    {
        foreach (StepRow row in _model.Steps)
        {
            var mark = new StepMark { VerticalAlignment = VerticalAlignment.Center };
            var title = new TextBlock { Style = (Style)Application.Current.Resources["SetupText"], VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Text = row.Title };
            var detail = new TextBlock { Style = (Style)Application.Current.Resources["SetupMeta"], VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 220 };
            var line = new Grid { Height = 32, ColumnSpacing = 12 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(title, 1);
            Grid.SetColumn(detail, 2);
            line.Children.Add(mark);
            line.Children.Add(title);
            line.Children.Add(detail);
            if (row.Step == SetupStep.CopyFiles)
            {
                // Use the real share of copied files, including when the window is resized.
                _copyTrack.Children.Add(_copyFill);
                _copyTrack.SizeChanged += (_, _) => UpdateCopy();
                Grid.SetColumn(_copyTrack, 1);
                Grid.SetColumnSpan(_copyTrack, 2);
                line.Children.Add(_copyTrack);
            }

            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(title, "setup.step." + row.Step);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(detail, "setup.step." + row.Step + ".detail");
            _panel.Children.Add(line);
            _rows.Add((row, line, mark, title, detail));
            row.PropertyChanged += (_, _) => ShowRow(row);
            ShowRow(row);
        }
    }

    private void RefreshSteps()
    {
        _copyTrack.Background = (Brush)Palette.Of(_panel, "SetupBorderBrush");
        _copyFill.Fill = (Brush)Palette.Of(_panel, "SetupAccentBrush");
        foreach (StepRow row in _model.Steps)
        {
            ShowRow(row);
        }
    }

    private void ShowRow(StepRow row)
    {
        (StepRow _, Grid _, StepMark mark, TextBlock title, TextBlock detail) = _rows.Single(entry => ReferenceEquals(entry.Row, row));
        mark.Show(row.State);
        if (row.Step == SetupStep.CopyFiles)
        {
            _copyTrack.Visibility = row.State == StepState.Running ? Visibility.Visible : Visibility.Collapsed;
        }
        string? status = row.State switch
        {
            StepState.Running => "SetupAccentBrush",
            StepState.Failed => "SetupDestructiveBrush",
            StepState.Waiting or StepState.Skipped => "SetupSubtleBrush",
            _ => null,
        };
        title.Foreground = (Brush)Palette.Of(_panel, status ?? "SetupForegroundBrush");
        detail.Foreground = (Brush)Palette.Of(_panel, status ?? "SetupSubtleBrush");
        title.FontWeight = row.State == StepState.Running ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        detail.Text = row.Detail;
        string state = row.State switch
        {
            StepState.Running => "under way",
            StepState.Done => "done",
            StepState.Unchanged => "nothing to change",
            StepState.Failed => "failed",
            StepState.Skipped => "not done",
            StepState.Removed => "undone",
            _ => "waiting",
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(title, $"{row.Title}, {state}");
    }
}
