using System.Globalization;
using Ag1.Desktop.Presentation.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A table of an answer as a real grid (v11 stage B, audit D10): its header in Geist Medium over a hairline, its rows apart by
/// a fainter one, each column aligned as the delimiter row says, and its cells' text styled and selectable. A cell wraps at a
/// readable width; a table wider than the column scrolls inside its block.
/// </summary>
internal sealed class TableView
{
    private const double CellWidth = 320;

    private readonly Grid _grid = new();
    private MarkdownTable? _shown;

    public TableView()
    {
        var scroll = new ScrollViewer
        {
            Content = _grid,
            HorizontalScrollMode = ScrollMode.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            IsTabStop = false,
        };
        Element = Ui.Block(scroll);
        Element.HorizontalAlignment = HorizontalAlignment.Left;
    }

    public Border Element { get; }

    public void Show(MarkdownTable table, string id)
    {
        AutomationProperties.SetAutomationId(_grid, id);
        AutomationProperties.SetName(_grid, string.Create(CultureInfo.CurrentCulture, $"Table of {table.Columns} columns and {table.Rows.Count} rows"));
        if (table.Equals(_shown))
        {
            return;
        }

        _shown = table;
        _grid.Children.Clear();
        _grid.RowDefinitions.Clear();
        _grid.ColumnDefinitions.Clear();
        for (int column = 0; column < table.Columns; column++)
        {
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        IReadOnlyList<IReadOnlyList<IReadOnlyList<MarkdownRun>>> rows = [table.Header, .. table.Rows];
        for (int row = 0; row < rows.Count; row++)
        {
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int column = 0; column < table.Columns; column++)
            {
                Border cell = Cell(rows[row][column], table.Alignments[column], header: row == 0, last: row == rows.Count - 1, string.Create(CultureInfo.InvariantCulture, $"{id}.cell{row}.{column}"));
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                _grid.Children.Add(cell);
            }
        }
    }

    /// <summary>Gives the table the automation id <paramref name="id"/>.</summary>
    public void Rename(string id) => AutomationProperties.SetAutomationId(_grid, id);

    private static Border Cell(IReadOnlyList<MarkdownRun> runs, MarkdownAlignment alignment, bool header, bool last, string id)
    {
        var text = new TextBlock
        {
            Style = Ui.Style(header ? "Ag1TextUiMedium" : "Ag1TextUi"),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            MaxWidth = CellWidth,
            TextAlignment = alignment switch
            {
                MarkdownAlignment.Center => TextAlignment.Center,
                MarkdownAlignment.Right => TextAlignment.Right,
                _ => TextAlignment.Left,
            },
        };
        AutomationProperties.SetAutomationId(text, id);
        string plain = string.Concat(runs.Select(static run => run.Text));
        AutomationProperties.SetName(text, plain.Length > 0 ? plain : "Empty cell");
        int link = 0;
        foreach (MarkdownRun run in runs)
        {
            foreach (Microsoft.UI.Xaml.Documents.Inline inline in InlineText.Of(run with { Bold = run.Bold && !header }, text, string.Create(CultureInfo.InvariantCulture, $"{id}.link.{++link}")))
            {
                text.Inlines.Add(inline);
            }
        }

        return new Border
        {
            Padding = new Thickness(12, 8, 12, 8),
            BorderBrush = Ui.Brush(header ? "Ag1BorderBrush" : "Ag1CardBrush"),
            BorderThickness = last ? new Thickness(0) : new Thickness(0, 0, 0, 1),
            Child = text,
        };
    }
}
