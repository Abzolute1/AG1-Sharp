using System.ComponentModel;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// One file's change as v11's inline diff block: a 32 px header with the file glyph, the path in the code font and the lines
/// added and removed, the transcript's only colour; under it the lines the model's calls show, added lines on the card colour
/// with a plus, removed ones struck in the quiet grey with a minus; and a full-width button for the rest of the lines. There is
/// no Open and no Undo: the desktop has no launcher for workspace files, and the Host's undo is per operation, not per file.
/// </summary>
internal sealed class FileChangeView
{
    private const int MostLines = 400;

    private readonly TextBlock _path = Ui.Text("Ag1TextCodeSmall");
    private readonly TextBlock _added = Ui.Text("Ag1TextMeta", string.Empty, "Ag1AddedBrush");
    private readonly TextBlock _removed = Ui.Text("Ag1TextMeta", string.Empty, "Ag1RemovedBrush");
    private readonly TextBlock _kind = Ui.Text("Ag1TextMeta");
    private readonly Border _rule = Ui.Rule();
    private readonly StackPanel _lines = new() { Padding = new Thickness(0, 4, 0, 4) };
    private readonly Button _more;
    private FileChange? _file;

    public FileChangeView()
    {
        _path.TextWrapping = TextWrapping.NoWrap;
        _path.IsTextSelectionEnabled = false;
        _path.TextTrimming = TextTrimming.CharacterEllipsis;
        var header = new Grid { Height = 32, ColumnSpacing = 8, Padding = new Thickness(12, 0, 12, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        FontIcon glyph = Ui.Glyph((char)0xE7C3, 14, "Ag1MutedForegroundBrush");
        var counts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        counts.Children.Add(_added);
        counts.Children.Add(_removed);
        counts.Children.Add(_kind);
        // The path takes what is left and is cut with an ellipsis, the counts keep their width (the polish list of 2026-12-03: a
        // stack let a long path push past the header and lose its name).
        var name = new Grid { ColumnSpacing = 8 };
        name.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        name.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(counts, 1);
        name.Children.Add(_path);
        name.Children.Add(counts);
        foreach (FrameworkElement part in (FrameworkElement[])[glyph, _path, counts, name])
        {
            part.VerticalAlignment = VerticalAlignment.Center;
        }

        Grid.SetColumn(name, 1);
        header.Children.Add(glyph);
        header.Children.Add(name);

        _more = new Button
        {
            Style = Ui.Style("Ag1QuietButton"),
            Foreground = Ui.Brush("Ag1SubtleForegroundBrush"),
            FontSize = 12,
            Height = 28,
            MinHeight = 28,
            Padding = new Thickness(12, 0, 12, 0),
            CornerRadius = new CornerRadius(0),
            BorderBrush = Ui.Brush("Ag1BorderBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
        };
        _more.Click += (_, _) => _file?.Toggle();

        var layout = new StackPanel();
        layout.Children.Add(header);
        layout.Children.Add(_rule);
        layout.Children.Add(_lines);
        layout.Children.Add(_more);
        Element = Ui.Block(layout);
    }

    public Border Element { get; }

    public void Bind(FileChange file, string id)
    {
        if (!ReferenceEquals(file, _file))
        {
            Unbind();
            _file = file;
            file.PropertyChanged += OnChanged;
        }

        AutomationProperties.SetAutomationId(_more, id + ".more");
        Show(file);
    }

    public void Unbind()
    {
        if (_file is { } file)
        {
            file.PropertyChanged -= OnChanged;
            _file = null;
        }
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_file is { } file)
        {
            Show(file);
        }
    }

    private void Show(FileChange file)
    {
        // The file's name first, where a cut never reaches it, then its folder.
        int slash = file.Path.LastIndexOf('/');
        _path.Text = slash > 0 && slash < file.Path.Length - 1 ? file.Path[(slash + 1)..] + "  " + file.Path[..slash] : file.Path;
        _path.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTipService.SetToolTip(_path, file.Path);
        _added.Text = file.Added;
        _removed.Text = file.Removed;
        _kind.Text = file.KindNote;
        _added.Visibility = file.Added.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _removed.Visibility = file.Removed.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _kind.Visibility = file.KindNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(Element, file.AutomationName);
        _rule.Visibility = _lines.Visibility = file.Shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _lines.Children.Clear();
        foreach (DiffLine line in file.Shown.Take(MostLines))
        {
            _lines.Children.Add(Line(line));
        }

        _more.Content = file.More;
        _more.Visibility = file.More.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_more, file.More.Length > 0 ? file.More + " of " + file.Path : file.Path);
    }

    private static Grid Line(DiffLine line) => DiffLines.Line(line);
}
