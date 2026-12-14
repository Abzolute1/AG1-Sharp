using System.ComponentModel;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Animation;

namespace Ag1.Desktop;

/// <summary>
/// The sidebar's sessions, grouped by workspace (plan revision 88, C33; v11 and audit D13). The list is given the shell's groups once
/// and never another source: the shell changes the groups and their rows in place, so a turn that starts or ends changes its one
/// row, and the list keeps its rows' containers, the selection and the scroll position. The selection follows the shell's
/// selected session; a change of selection the list makes while the shell reconciles is not the user's, and the shell's is put
/// back. Each row's container carries the session's id and its state in words for UI Automation, kept true as the row changes;
/// the rows' ages move on every half minute. The open look is the row's <see cref="SessionRow.IsOpen"/>, set on its container whenever
/// either changes, never the list's own selection state.
/// </summary>
internal sealed class SessionsSidebar
{
    private readonly ShellViewModel _shell;
    private readonly ListView _list;
    private readonly Action<SessionItem?> _chosen;
    private readonly Dictionary<SessionRow, ListViewItem> _named = [];
    private readonly HashSet<SessionRow> _watched = [];
    private readonly DispatcherQueueTimer _clock;
    private bool _syncing;
    private string? _open;

    public SessionsSidebar(ShellViewModel shell, CollectionViewSource source, ListView list, Action<SessionItem?> chosen)
    {
        _shell = shell;
        _list = list;
        _chosen = chosen;

        // The rows are kept; they must not slide in when the list first fills or a session is made.
        list.ItemContainerTransitions = new TransitionCollection();
        source.Source = shell.Groups.Groups;
        list.ItemsSource = source.View;
        list.ChoosingGroupHeaderContainer += (_, args) =>
        {
            // Each workspace's heading is named for a screen reader, its id the workspace's name (contract 8).
            if (args.Group is SessionGroup group)
            {
                args.GroupHeaderContainer ??= new ListViewHeaderItem();
                AutomationProperties.SetAutomationId(args.GroupHeaderContainer, "sidebar.group." + group.Name);
                AutomationProperties.SetName(args.GroupHeaderContainer, group.AccessibleName);
            }
        };
        list.ContainerContentChanging += (_, args) => Describe(args);
        list.SelectionChanged += (_, args) => OnSelectionChanged(args);
        shell.PropertyChanged += OnShellChanged;

        _clock = list.DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(30);
        _clock.IsRepeating = true;
        _clock.Tick += (_, _) => shell.Groups.Tick(TimeProvider.System.GetUtcNow());
        _clock.Start();
        Select();
    }

    /// <summary>Selects the shell's selected session's row, or none; the change is the shell's, not the user's.</summary>
    private void Select()
    {
        SessionRow? row = _shell.Groups.Find(_shell.SelectedSession?.SessionId);
        if (ReferenceEquals(_list.SelectedItem, row))
        {
            return;
        }

        _syncing = true;
        try
        {
            _list.SelectedItem = row;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.Equals(args.PropertyName, nameof(ShellViewModel.SelectedSession), StringComparison.Ordinal))
        {
            Select();

            // Only another session opening settles the rows: the Host's refresh of the open one leaves a real hover where it is.
            string? open = _shell.SelectedSession?.SessionId;
            if (!string.Equals(open, _open, StringComparison.Ordinal))
            {
                _open = open;
                Settle(_shell.Groups.Find(open));
            }
        }
    }

    /// <summary>
    /// Puts every shown row but <paramref name="kept"/>'s back to rest. A row's hover and press are the list control's to end, and it
    /// ends them only when it hears the pointer leave: a row the list moved under a still pointer, or one the pointer left through the
    /// window's title bar, could keep its fill, one shade from the open fill, and read as a second open row (the owner's screenshot of
    /// 2026-12-03). Another session opening, or the pointer entering the title bar, says no other row is under the pointer; its next
    /// move brings a real hover back.
    /// </summary>
    public void Settle(SessionRow? kept)
    {
        foreach ((SessionRow row, ListViewItem container) in _named)
        {
            if (!ReferenceEquals(row, kept) && ReferenceEquals(_list.ItemFromContainer(container), row))
            {
                _ = VisualStateManager.GoToState(container, container.IsSelected ? "Selected" : "Normal", useTransitions: false);
            }
        }
    }

    /// <summary>Shows <paramref name="container"/>'s row as the open session's or not (the template's OpenStates).</summary>
    private static void ShowOpen(ListViewItem container, bool open)
    {
        _ = container.ApplyTemplate();
        _ = VisualStateManager.GoToState(container, open ? "Open" : "NotOpen", useTransitions: false);
    }

    private void OnSelectionChanged(SelectionChangedEventArgs args)
    {
        if (_syncing)
        {
            return;
        }

        if (_shell.IsReplacing)
        {
            // A group moved or a row left while the shell reconciled: the list's own change. The shell's selection is put back.
            _ = _list.DispatcherQueue.TryEnqueue(Select);
            return;
        }

        if (_list.SelectedItem is SessionRow chosen)
        {
            _chosen(chosen.Item);
        }
        else if (args.RemovedItems.Count > 0 && args.AddedItems.Count == 0 && _shell.Sessions.Count > 0)
        {
            _chosen(null);
        }
    }

    /// <summary>Each row's container carries the session's id and its state in words for UI Automation (contract 8).</summary>
    private void Describe(ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not SessionRow row || args.ItemContainer is not ListViewItem container)
        {
            return;
        }

        foreach (SessionRow named in _named.Where(pair => ReferenceEquals(pair.Value, container)).Select(static pair => pair.Key).ToArray())
        {
            _ = _named.Remove(named);
        }

        _named[row] = container;
        AutomationProperties.SetAutomationId(container, "sidebar.session." + row.SessionId);
        AutomationProperties.SetName(container, row.AccessibleName);
        AutomationProperties.SetHelpText(container, "Session id " + row.SessionId);

        // A container made or reused for this row reads as open exactly when the row does, whatever it showed before.
        ShowOpen(container, row.IsOpen);
        if (_watched.Add(row))
        {
            row.PropertyChanged += OnRowChanged;
        }
    }

    /// <summary>A row's words or its open look changed in place: its container follows, while it shows that row.</summary>
    private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is not SessionRow row || !_named.TryGetValue(row, out ListViewItem? container) || !ReferenceEquals(_list.ItemFromContainer(container), row))
        {
            return;
        }

        if (string.Equals(args.PropertyName, nameof(SessionRow.AccessibleName), StringComparison.Ordinal))
        {
            AutomationProperties.SetName(container, row.AccessibleName);
        }
        else if (string.Equals(args.PropertyName, nameof(SessionRow.IsOpen), StringComparison.Ordinal))
        {
            ShowOpen(container, row.IsOpen);
        }
    }
}
