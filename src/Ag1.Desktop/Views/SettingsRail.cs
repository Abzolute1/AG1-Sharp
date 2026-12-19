using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Views.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Ag1.Desktop.Views;

/// <summary>Navigation, search and focus for the expanded sidebar and compact icon rail.</summary>
internal sealed class SettingsRail(SettingsPage owner)
{
    /// <summary>The list's width with its words, as the XAML sets it.</summary>
    private const double ListWide = 260;

    /// <summary>The list's width as icons alone: a 40 px row inside its 8 px padding either side.</summary>
    private const double ListNarrow = 56;

    /// <summary>
    /// The narrowest column a page reads in: a row's name and its line beside a 200 px choice. Below it beside the full list (a small
    /// window, or a large interface size, the craft audit of 2026-12-11, where a row's line ran a word a line), the list is icons alone.
    /// </summary>
    private const double ReadableColumn = 480;

    private string _query = string.Empty;
    private TextBox? _search;
    private bool _narrow;
    private bool _searchOpen;

    private bool IconsOnly => _narrow && !_searchOpen;

    public bool Searching => !string.IsNullOrWhiteSpace(_query);

    internal void Attach()
    {
        owner.Loaded += (_, _) => FocusNavigation();
        owner.BackHost.Content = SettingsNav.Back(owner.Back);
        owner.SearchHost.Content = SettingsControls.Search("Search settings", Search, "settings.search", out TextBox box);
        _search = box;
        box.KeyDown += OnSearchKey;
        owner.NavScroll.SizeChanged += (_, _) => RevealSelection();
        owner.PageList.SizeChanged += (_, _) => RevealSelection();
        owner.FindButton.Content = SettingsNav.Icon(SettingsNav.SearchIcon, 16);
        owner.FindButton.Click += (_, _) => Find();
        owner.CloseRail.PointerPressed += (_, args) =>
        {
            args.Handled = true;
            CollapseSearch();
        };

        var escape = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (_query.Length > 0 && _search is { } search)
            {
                search.Text = string.Empty;
                return;
            }

            if (_searchOpen)
            {
                CollapseSearch();
                owner.FindButton.Focus(FocusState.Keyboard);
                return;
            }

            owner.Back();
        };
        owner.KeyboardAccelerators.Add(escape);
        var find = new KeyboardAccelerator { Key = Windows.System.VirtualKey.F, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        find.Invoked += (_, args) =>
        {
            args.Handled = true;
            Find();
        };
        owner.KeyboardAccelerators.Add(find);
        owner.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        owner.Root.SizeChanged += (_, args) => Narrow(args.NewSize.Width < ListWide + (2 * SettingsPage.Gutter) + ReadableColumn);
    }

    /// <summary>The list: every page, or what the search finds while it holds words.</summary>
    internal void FillList()
    {
        // The list is made anew; the row that had the focus (the one just pressed, most often) hands it to its successor, so the focus
        // neither jumps into the page with a ring nobody asked for nor leaves a keyboard user's place in the list.
        (string Id, FocusState State)? focused = owner.XamlRoot is { } root
            && FocusManager.GetFocusedElement(root) is Button { FocusState: not FocusState.Unfocused } had
            && FocusTree.IsWithin(had, owner.PageList)
            ? (AutomationProperties.GetAutomationId(had), had.FocusState)
            : null;
        Fill();
        UpdateRail();
        if (focused is { } was && SettingsSearch.Rows(owner.PageList).FirstOrDefault(button => string.Equals(AutomationProperties.GetAutomationId(button), was.Id, StringComparison.Ordinal)) is { } successor)
        {
            _ = successor.Focus(was.State);
        }
    }

    private void Fill()
    {
        if (_query.Trim().Length > 0)
        {
            SettingsNav.Found(owner.PageList, _query, owner.Shown, Pick, (page, setting) => Faults.Run(() => owner.ShowSettingAsync(page, setting)));
        }
        else
        {
            SettingsNav.Fill(owner.PageList, owner.Shown, Count, Pick);
        }
    }

    private void Find()
    {
        if (_narrow)
        {
            _searchOpen = true;
            UpdateRail();
        }

        _ = _search?.Focus(FocusState.Keyboard);
        _search?.SelectAll();
    }

    // Arriving from outside Settings should not focus a destructive action or scroll to a
    // control in the form. A click or Tab within the navigation always keeps its focus state.
    internal void FocusNavigation()
    {
        if (owner.XamlRoot is not { } root || !owner.IsLoaded || owner.Visibility != Visibility.Visible
            || FocusManager.GetFocusedElement(root) is DependencyObject target && FocusTree.IsWithin(target, owner.Rail))
        {
            return;
        }

        if (IconsOnly)
        {
            owner.FindButton.Focus(FocusState.Programmatic);
        }
        else
        {
            _search?.Focus(FocusState.Programmatic);
        }
    }

    private void Pick(string page)
    {
        CollapseSearch();
        owner.Context?.Nav.Show(page);
    }

    internal void CollapseSearch()
    {
        if (_searchOpen)
        {
            _searchOpen = false;
            if (_search is { Text.Length: > 0 } field)
            {
                field.Text = string.Empty;
            }

            UpdateRail();
        }
    }

    internal void RevealSelection()
    {
        _ = owner.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_query.Length == 0 && owner.IsLoaded && owner.Visibility == Visibility.Visible && SettingsSection.Of(owner.Shown) is { } page)
            {
                owner.NavScroll.UpdateLayout();
                Button? selected = SettingsSearch.Rows(owner.PageList).FirstOrDefault(row =>
                    string.Equals(AutomationProperties.GetAutomationId(row), page.AutomationId, StringComparison.Ordinal));
                if (selected is not null)
                {
                    SettingsLayout.KeepVisible(owner.NavScroll, selected);
                }
            }
        });
    }

    private void OnSearchKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == Windows.System.VirtualKey.Down && SettingsSearch.Rows(owner.PageList).FirstOrDefault() is { } first)
        {
            args.Handled = first.Focus(FocusState.Keyboard);
        }
        else if (args.Key == Windows.System.VirtualKey.Enter && SettingsIndex.Find(_query) is [var hit, ..])
        {
            args.Handled = true;
            if (hit.Settings is [var setting, ..] && !string.Equals(hit.Page.Label, _query.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                Faults.Run(() => owner.ShowSettingAsync(hit.Page.Page, setting.Name));
            }
            else
            {
                Pick(hit.Page.Page);
            }
        }
    }

    private void Search(string words)
    {
        _query = words;
        FillList();
        if (_query.Length > 0)
        {
            _ = owner.NavScroll.ChangeView(null, 0, null, disableAnimation: true);
        }
        else
        {
            RevealSelection();
        }
    }

    /// <summary>A page's count in the list: the library's models for Local models; none for the others.</summary>
    private int? Count(string page) =>
        string.Equals(page, "models.local", StringComparison.Ordinal) && owner.Context?.Shell.Settings?.Page(static (calls, ui) => new LocalModelsViewModel(calls, ui)) is { State: SettingsPageState.Ready or SettingsPageState.Empty } models
            ? models.Count
            : null;

    /// <summary>The list as icons alone, or with its words again; the search is put away while it is narrow.</summary>
    private void Narrow(bool narrow)
    {
        if (narrow == _narrow)
        {
            return;
        }

        _narrow = narrow;
        _searchOpen = narrow && _search is { Text.Length: > 0 };
        owner.NavColumn.Width = new GridLength(narrow ? ListNarrow : ListWide);
        UpdateRail();
        RevealSelection();
        owner.ListWidthUpdated();
    }

    private void UpdateRail()
    {
        bool compact = IconsOnly;
        owner.Rail.Width = compact ? ListNarrow : ListWide;
        owner.CloseRail.Visibility = _searchOpen ? Visibility.Visible : Visibility.Collapsed;
        owner.SectionScroll.IsHitTestVisible = !_searchOpen;
        owner.Rail.TabFocusNavigation = _searchOpen ? KeyboardNavigationMode.Cycle : KeyboardNavigationMode.Local;
        owner.SearchHost.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        owner.FindButton.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        foreach (TextBlock category in owner.PageList.Children.OfType<TextBlock>())
        {
            category.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        }

        SettingsNav.Narrow(owner.BackHost.Content is Button back ? [back, .. SettingsSearch.Rows(owner.PageList)] : SettingsSearch.Rows(owner.PageList), compact);
    }

    /// <summary>Refreshes the list's counts, as a page's view learns them.</summary>
    internal void Recount()
    {
        if (string.IsNullOrWhiteSpace(_query) && SettingsSection.Of("models.local") is { } section
            && SettingsSearch.Rows(owner.PageList).FirstOrDefault(row => string.Equals(AutomationProperties.GetAutomationId(row), section.AutomationId, StringComparison.Ordinal)) is { } local)
        {
            SettingsNav.SetCount(local, section, Count(section.Page));
            SettingsNav.Narrow([local], IconsOnly);
        }
    }
}
