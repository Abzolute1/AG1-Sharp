using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop;

/// <summary>
/// The navigation keeps one set of page actions. Search shows matching settings below each matching page.
/// </summary>
internal static class SettingsNav
{
    /// <summary>The data of the back arrow at the list's top.</summary>
    public const string BackIcon = "M13,8 H3.5 M7,4.2 L3.2,8 L7,11.8";

    /// <summary>The data of the search field's magnifier.</summary>
    public const string SearchIcon = "M11,7 A4,4 0 1 1 3,7 A4,4 0 1 1 11,7 M10,10 L13.2,13.2";

    /// <summary>The data of a dropdown's chevron.</summary>
    public const string ChevronIcon = "M4.5,6.5 L8,10 L11.5,6.5";

    /// <summary>Fills <paramref name="list"/> with every page, <paramref name="shown"/> marked, each with the count <paramref name="count"/> gives it.</summary>
    public static void Fill(Panel list, string shown, Func<string, int?> count, Action<string> chosen)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(count);
        list.Children.Clear();
        string? previous = null;
        foreach (SettingsSection page in SettingsSection.All)
        {
            if (!string.Equals(page.Category, previous, StringComparison.Ordinal))
            {
                var heading = new TextBlock
                {
                    Text = page.Category,
                    Style = Style("Ag1SettingsCategory"),
                    Margin = new Thickness(8, previous is null ? 4 : 18, 8, 6),
                };
                AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
                list.Children.Add(heading);
                previous = page.Category;
            }

            list.Children.Add(Row(page, string.Equals(page.Page, shown, StringComparison.Ordinal), count(page.Page), chosen));
        }
    }

    /// <summary>
    /// Fills <paramref name="list"/> with what <paramref name="query"/> finds: each page that matches or holds a match, and under it the
    /// settings that match; one quiet line when nothing does.
    /// </summary>
    public static void Found(Panel list, string query, string shown, Action<string> chosen, Action<string, string> reveal)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(reveal);
        list.Children.Clear();
        IReadOnlyList<SettingsHit> hits = SettingsIndex.Find(query);
        foreach (SettingsHit hit in hits)
        {
            list.Children.Add(Row(hit.Page, string.Equals(hit.Page.Page, shown, StringComparison.Ordinal), null, chosen));
            foreach (SettingsEntry entry in hit.Settings)
            {
                list.Children.Add(SettingRow(hit.Page, entry, reveal));
            }
        }

        if (hits.Count == 0)
        {
            var none = new TextBlock { Text = "No setting matches these words", Style = Style("Ag1TextHelp"), Margin = new Thickness(8, 8, 8, 0) };
            AutomationProperties.SetLiveSetting(none, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            list.Children.Add(none);
        }
    }

    /// <summary>A 16 px icon of the list, a stroked path in the quiet secondary colour.</summary>
    public static Microsoft.UI.Xaml.Shapes.Path Icon(string data, double size)
    {
        var icon = (Microsoft.UI.Xaml.Shapes.Path)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            "<Path xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Data=\"" + data + "\" />");
        icon.Width = size;
        icon.Height = size;
        icon.Stretch = Stretch.None;
        icon.Stroke = Brush("Ag1MutedForegroundBrush");
        icon.StrokeThickness = 1.2;
        icon.StrokeStartLineCap = PenLineCap.Round;
        icon.StrokeEndLineCap = PenLineCap.Round;
        icon.StrokeLineJoin = PenLineJoin.Round;
        icon.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAccessibilityView(icon, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return icon;
    }

    /// <summary>The list's "Back" row, which returns to the session.</summary>
    public static Button Back(Action back)
    {
        ArgumentNullException.ThrowIfNull(back);
        var row = new Button { Style = Style("Ag1SettingsNav"), Content = Words(Icon(BackIcon, 16), "Back to app", shown: false) };
        AutomationProperties.SetAutomationId(row, "settings.back");
        AutomationProperties.SetName(row, "Back to app");
        row.Click += (_, _) => back();
        return row;
    }

    /// <summary>
    /// The list's rows, and its Back, as icons alone (<paramref name="narrow"/>) or with their words: in a window too narrow for the list
    /// and a readable page beside it, each row keeps its icon centred and says its name as a tooltip and to a screen reader.
    /// </summary>
    public static void Narrow(IEnumerable<Button> rows, bool narrow)
    {
        ArgumentNullException.ThrowIfNull(rows);
        foreach (Button row in rows)
        {
            if (row.Content is not Grid words)
            {
                // A setting the search found is words alone; the search is put away while the list is narrow.
                continue;
            }

            words.ColumnSpacing = narrow ? 0 : 9;
            foreach (TextBlock text in words.Children.OfType<TextBlock>())
            {
                text.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            }

            row.HorizontalContentAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            ToolTipService.SetToolTip(row, narrow ? AutomationProperties.GetName(row) : null);
        }
    }

    // A library refresh must not remove the focused navigation button.
    internal static void SetCount(Button row, SettingsSection page, int? count)
    {
        if (row.Content is Grid words)
        {
            if (words.Children.OfType<TextBlock>().FirstOrDefault(static item => Grid.GetColumn(item) == 2) is { } previous)
            {
                _ = words.Children.Remove(previous);
            }

            if (count is > 0 and { } number)
            {
                var counted = new TextBlock { Text = number.ToString(System.Globalization.CultureInfo.InvariantCulture), Style = Style("Ag1TextHelp"), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(counted, 2);
                words.Children.Add(counted);
            }
        }

        AutomationProperties.SetName(row, page.Label + (count is > 0 and { } many ? ", " + many.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty));
    }

    private static Grid Row(SettingsSection page, bool shown, int? count, Action<string> chosen)
    {
        Grid words = Words(Icon(page.Icon, 16), page.Label, shown);
        var row = new Button { Style = Style(shown ? "Ag1SettingsNavShown" : "Ag1SettingsNav"), Content = words };
        AutomationProperties.SetAutomationId(row, page.AutomationId);
        SetCount(row, page, count);
        AutomationProperties.SetItemStatus(row, shown ? "shown" : string.Empty);
        string name = page.Page;
        row.Click += (_, _) => chosen(name);
        var place = new Grid();
        place.Children.Add(row);
        return place;
    }

    /// <summary>A setting found by the search: its name indented under its page's row, the page's own words in its name for a screen reader.</summary>
    private static Button SettingRow(SettingsSection page, SettingsEntry entry, Action<string, string> reveal)
    {
        var words = new TextBlock { Text = entry.Name, Style = Style("Ag1TextInterface"), Foreground = Brush("Ag1MutedForegroundBrush"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(28, 0, 0, 0) };
        var row = new Button { Style = Style("Ag1SettingsNav"), Content = words };
        AutomationProperties.SetAutomationId(row, page.AutomationId + ".found." + entry.Key);
        AutomationProperties.SetName(row, entry.Name + ", in " + page.Label);
        row.Click += (_, _) => reveal(page.Page, entry.Name);
        return row;
    }

    private static Grid Words(Microsoft.UI.Xaml.Shapes.Path icon, string label, bool shown)
    {
        var words = new Grid { ColumnSpacing = 9 };
        words.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        words.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        words.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        icon.Stroke = Brush(shown ? "Ag1ForegroundBrush" : "Ag1MutedForegroundBrush");
        words.Children.Add(icon);
        var text = new TextBlock
        {
            Text = label,
            Style = Style("Ag1SettingsNavLabel"),
            Foreground = Brush(shown ? "Ag1ForegroundBrush" : "Ag1SoftForegroundBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(text, 1);
        words.Children.Add(text);
        return words;
    }

    private static Style Style(string key) => (Style)Application.Current.Resources[key];

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
