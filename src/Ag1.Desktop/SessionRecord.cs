using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>
/// The session record (plan revision 88, design notes C33): contract 3's views (Task, Plans, Evidence,
/// Context, Episodes, History, Advanced) in a page of the main region, opened on purpose from the session's menus and never
/// on screen by default. Advanced has no tab of its own; History's rows select its hidden one. Which view is shown is the
/// view's own state.
/// </summary>
internal sealed class SessionRecord
{
    private readonly SelectorBar _tabs;
    private readonly IReadOnlyList<(string Tag, FrameworkElement View)> _views;
    private readonly FrameworkElement _laterTab;
    private readonly Action<string> _showPage;
    private readonly Action _journalWanted;
    private string _shown = "task";

    public SessionRecord(RecordParts parts, Action<string> showPage, Action journalWanted)
    {
        ArgumentNullException.ThrowIfNull(parts);
        _tabs = parts.Tabs;
        _views = parts.Views;
        _laterTab = parts.LaterTab;
        _showPage = showPage;
        _journalWanted = journalWanted;
        parts.Back.Click += (_, _) => showPage(string.Empty);
        parts.Tabs.SelectionChanged += (_, _) =>
        {
            if (_tabs.SelectedItem?.Tag is string tag)
            {
                _shown = tag;
            }

            ShowTab();
        };
    }

    /// <summary>Opens the record on <paramref name="view"/>.</summary>
    public void Open(string view)
    {
        _shown = view;
        _tabs.SelectedItem = _tabs.Items.FirstOrDefault(item => string.Equals(item.Tag as string, view, StringComparison.Ordinal));
        _showPage("record");
        ShowTab();
    }

    /// <summary>Shows the chosen view, or the note of a view still to come; every view but Task reads the journal.</summary>
    private void ShowTab()
    {
        bool known = false;
        foreach ((string viewTag, FrameworkElement shown) in _views)
        {
            bool chosen = string.Equals(viewTag, _shown, StringComparison.Ordinal);
            shown.Visibility = chosen ? Visibility.Visible : Visibility.Collapsed;
            known |= chosen;
        }

        _laterTab.Visibility = known ? Visibility.Collapsed : Visibility.Visible;
        if (_shown is "context" or "history" or "evidence" or "episodes" or "plans")
        {
            _journalWanted();
        }
    }
}
