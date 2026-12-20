using System.Collections.Specialized;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The work list (Session-v11; the owner's step list of 2026-12-03 and 2026-12-04): one quiet line in the muted grey, "Read 2 files,
/// ran 2 commands, edited NOTES.md", with a small chevron, that opens into thin single rows inside a faint frame. No table, no header
/// bar, no bold, no ring: what runs now is said once, by the running line under the turn. Its rows are views kept in step with the
/// block's rows, changed in place as calls run and end; a long run of one kind shows its first rows and a quiet "8 more" that opens the
/// rest. Whether it is open is the block's: folded until the reader opens it.
/// </summary>
internal sealed class WorkView : BlockView
{
    private const string Closed = "\uE76C";
    private const string Open = "\uE70D";

    private readonly Button _header;
    private readonly Grid _symbol = new() { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
    private WorkSymbol? _drawnSymbol;
    private readonly Run _summary = new();
    private readonly Run _chevron = new() { FontFamily = Ui.Icons, FontSize = 10 };
    private readonly Border _frame;
    private readonly StackPanel _rows = new();
    private readonly Button _moreRows;
    private readonly StackPanel _marks = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly List<WorkRowView> _views = [];
    private IReadOnlyList<SiteMark>? _drawnMarks;
    private string _drawnMore = string.Empty;
    private WorkBlock? _work;

    public WorkView()
    {
        TextBlock line = ReadingType.Body(new TextBlock
        {
            Style = Ui.Style("Ag1TextBody"),
            Foreground = Ui.Brush("Ag1SubtleForegroundBrush"),
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsTextSelectionEnabled = false,
        });
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(line, FontNumeralAlignment.Tabular);
        line.Inlines.Add(_summary);
        line.Inlines.Add(new Run { Text = "  " });
        line.Inlines.Add(_chevron);
        line.VerticalAlignment = VerticalAlignment.Center;

        // The sites its web steps drew on lead the line, so that the answer's sources show at a glance even when it is folded.
        var content = new Grid { ColumnSpacing = 8 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        AutomationProperties.SetAccessibilityView(_marks, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        content.Children.Add(_symbol);
        content.Children.Add(_marks);
        Grid.SetColumn(line, 1);
        content.Children.Add(line);
        _header = new Button
        {
            Style = Ui.Style("Ag1WorkLineButton"),
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        _header.Click += (_, _) => _work?.Toggle();

        _moreRows = new Button
        {
            Style = Ui.Style("Ag1CompactButton"),
            Foreground = Ui.Brush("Ag1SubtleForegroundBrush"),
            Margin = new Thickness(12, 4, 0, 4),
            Visibility = Visibility.Collapsed,
        };
        _moreRows.Click += (_, _) => _work?.ShowAllRows();

        _frame = new Border
        {
            BorderBrush = Ui.Brush("Ag1MutedBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Child = _rows,
            Margin = new Thickness(0, 10, 0, 0),
        };

        var layout = new StackPanel();
        layout.Children.Add(_header);
        layout.Children.Add(_frame);
        Children.Add(layout);
    }

    internal UIElement ChangeTarget(WorkRow row)
    {
        int index = _work?.Rows.IndexOf(row) ?? -1;
        return index >= 0 && index < _views.Count ? _views[index].Element : this;
    }

    protected override void Show(TranscriptBlock block)
    {
        var work = (WorkBlock)block;
        if (!ReferenceEquals(work, _work))
        {
            if (_work is { } old)
            {
                old.Rows.CollectionChanged -= OnRows;
            }

            _work = work;
            work.Rows.CollectionChanged += OnRows;
        }

        Rows();
        Changed(block, null);
    }

    protected override void Changed(TranscriptBlock block, string? property)
    {
        var work = (WorkBlock)block;
        _summary.Text = work.Summary;
        _chevron.Text = work.IsExpanded ? Open : Closed;
        if (!ReferenceEquals(_drawnMarks, work.Marks) || !string.Equals(_drawnMore, work.MarksMore, StringComparison.Ordinal))
        {
            (_drawnMarks, _drawnMore) = (work.Marks, work.MarksMore);
            SiteIcons.Marks(_marks, work.Marks, work.MarksMore);
        }

        _symbol.Visibility = work.Marks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_drawnSymbol != work.Symbol)
        {
            _symbol.Children.Clear();
            _symbol.Children.Add(SettingsNav.Icon(SymbolPath(work.Symbol), 16));
            _drawnSymbol = work.Symbol;
        }

        if (property is null or nameof(WorkBlock.FoldAfter) or nameof(WorkBlock.MoreRows))
        {
            More(work);
        }

        _frame.Visibility = work.IsExpanded && work.Rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetAutomationId(_header, work.AutomationId);
        AutomationProperties.SetName(_header, work.AutomationName);
        ToolTipService.SetToolTip(_header, work.Summary + (work.IsExpanded ? "\nHide steps" : "\nShow steps"));
    }

    protected override void Release(TranscriptBlock block)
    {
        ((WorkBlock)block).Rows.CollectionChanged -= OnRows;
        _work = null;
        foreach (WorkRowView view in _views)
        {
            view.Unbind();
        }
    }

    // Only these application-owned paths reach the icon factory. A model's text is never markup.
    private static string SymbolPath(WorkSymbol symbol) => symbol switch
    {
        WorkSymbol.Terminal => "M3.5,2.5 H12.5 Q14.5,2.5 14.5,4.5 V11.5 Q14.5,13.5 12.5,13.5 H3.5 Q1.5,13.5 1.5,11.5 V4.5 Q1.5,2.5 3.5,2.5 Z M4.5,6 L6.5,8 L4.5,10 M8.5,10 H11.5",
        WorkSymbol.Search => "M11.5,6.5 A5,5 0 1 1 1.5,6.5 A5,5 0 1 1 11.5,6.5 Z M10,10 L14,14",
        WorkSymbol.Edit => "M2,14 L3,10.5 L11.5,2 Q12.5,1 13.5,2.5 Q15,3.5 14,4.5 L5.5,13 Z M10,3.5 L12.5,6",
        WorkSymbol.Document => "M3,1.5 H9 L13,5.5 V14.5 H3 Z M9,1.5 V5.5 H13 M5.5,8.5 H10.5 M5.5,11 H9",
        WorkSymbol.Check => "M14.5,8 A6.5,6.5 0 1 1 1.5,8 A6.5,6.5 0 1 1 14.5,8 Z M5,8 L7,10 L11,6",
        _ => "M2,2 H14 V14 H2 Z M5,5.5 H11 M5,8 H11 M5,10.5 H9",
    };

    private void OnRows(object? sender, NotifyCollectionChangedEventArgs args) => Rows();

    /// <summary>Keeps one row view per row, in order, each bound to its row, the first and last rounded to the frame.</summary>
    private void Rows()
    {
        if (_work is not { } work)
        {
            return;
        }

        _rows.Children.Remove(_moreRows);
        while (_views.Count < work.Rows.Count)
        {
            var view = new WorkRowView();
            _views.Add(view);
            _rows.Children.Add(view.Element);
        }

        while (_views.Count > work.Rows.Count)
        {
            _views[^1].Unbind();
            _rows.Children.Remove(_views[^1].Element);
            _views.RemoveAt(_views.Count - 1);
        }

        for (int index = 0; index < _views.Count; index++)
        {
            _views[index].Bind(work.Rows[index]);
            _views[index].Place(first: index == 0, last: index == _views.Count - 1);
        }

        More(work);
        _frame.Visibility = work.IsExpanded && work.Rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Puts "N more" after the last row shown of a folded run, or takes it away.</summary>
    private void More(WorkBlock work)
    {
        _rows.Children.Remove(_moreRows);
        if (work.FoldAfter < 0 || work.FoldAfter >= _views.Count || work.MoreRows.Length == 0)
        {
            _moreRows.Visibility = Visibility.Collapsed;
            return;
        }

        _moreRows.Content = work.MoreRows;
        AutomationProperties.SetName(_moreRows, "Show " + work.MoreRows + " steps");
        AutomationProperties.SetAutomationId(_moreRows, work.MoreRowsId);
        _moreRows.Visibility = Visibility.Visible;
        _rows.Children.Insert(work.FoldAfter + 1, _moreRows);
    }
}
