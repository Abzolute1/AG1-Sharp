using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>
/// The sidebar (v11): New session, Search, Workspaces, the sessions grouped by workspace, Settings and the Host's state. Choosing
/// a row opens its session through the window's navigation, so that back returns to where the window was. A row's menu offers
/// what can be done to its session.
/// </summary>
internal sealed partial class Sidebar : UserControl
{
    public Sidebar()
    {
        InitializeComponent();
    }

    private SessionsSidebar? _sessions;

    /// <summary>The window's shared state; null until the window attaches it.</summary>
    internal ShellContext? Context { get; private set; }

    /// <summary>
    /// The pointer entered the window's title bar, so nothing in the sidebar is under it: New session, the other buttons and every row go
    /// back to rest. The title bar's drag area is Windows' own, and a control the pointer leaves through it may never hear that it left:
    /// New session, right under the bar, could keep its hover and read as selected (the owner's screenshot of 2026-12-03).
    /// </summary>
    internal void Settle()
    {
        foreach (Button button in new[] { NewSessionButton, SearchButton, WorkspacesButton, SettingsButton, HostStatus })
        {
            _ = VisualStateManager.GoToState(button, button.IsEnabled ? "Normal" : "Disabled", useTransitions: false);
        }

        _sessions?.Settle(kept: null);
    }

    /// <summary>Attaches the window's state and wires the sidebar's controls to it.</summary>
    internal void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        _sessions = new SessionsSidebar(context.Shell, SessionGroupsSource, SessionsList, chosen => Choose(context, chosen));
        NewSessionButton.Click += (_, _) => Faults.Run(() => context.Commands.NewSessionAsync(NewSessionButton));
        SearchButton.Click += (_, _) => context.Commands.OpenPalette();
        WorkspacesButton.Click += (_, _) => Toggle(context, "workspaces");
        SettingsButton.Click += (_, _) => Toggle(context, "settings");
        StartHostButton.Click += (_, _) => Faults.Run(() => context.Shell.ConnectAsync(startHost: true, CancellationToken.None));

        // F2 renames the session in hand in place, as in Explorer; Delete asks once before deleting it.
        SessionsList.KeyDown += (_, args) =>
        {
            if (SessionsList.SelectedItem is not SessionRow row || row.IsRenaming)
            {
                return;
            }

            if (args.Key == Windows.System.VirtualKey.F2)
            {
                args.Handled = true;
                row.IsRenaming = true;
            }
            else if (args.Key == Windows.System.VirtualKey.Delete && SessionsList.ContainerFromItem(row) is FrameworkElement container)
            {
                args.Handled = true;
                SessionActions.ConfirmDelete(row.Item, context, container);
            }
        };
        Bindings.Update();
    }

    /// <summary>Shows <paramref name="page"/>, or the sessions when it is shown already.</summary>
    private static void Toggle(ShellContext context, string page) => context.Nav.Show(string.Equals(context.Nav.Page, page, StringComparison.Ordinal) ? string.Empty : page);

    /// <summary>A row was chosen: its session opens; a row let go leaves no session chosen.</summary>
    private static void Choose(ShellContext context, SessionItem? chosen)
    {
        if (chosen is null)
        {
            context.Shell.SelectedSession = null;
            return;
        }

        context.Nav.Open(chosen);
        context.Commands.CloseOverlays();
    }

    /// <summary>A row's menu, made as it opens so that it offers what holds now.</summary>
    /// <summary>The rename field opened: the keyboard goes to it with the title selected.</summary>
    private void OnRenameShown(object sender, RoutedEventArgs _)
    {
        if (sender is TextBox { Visibility: Visibility.Visible } field)
        {
            field.Focus(FocusState.Programmatic);
            field.SelectAll();
        }
    }

    /// <summary>Enter keeps the new title; Esc goes back to the old one.</summary>
    private void OnRenameKey(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs args)
    {
        if (sender is not TextBox { Tag: SessionRow row } field)
        {
            return;
        }

        if (args.Key == Windows.System.VirtualKey.Enter)
        {
            args.Handled = true;
            Rename(row, field.Text);
        }
        else if (args.Key == Windows.System.VirtualKey.Escape)
        {
            args.Handled = true;
            row.IsRenaming = false;
            SessionsList.Focus(FocusState.Keyboard);
        }
    }

    /// <summary>Leaving the field keeps what it holds, as leaving a cell does.</summary>
    private void OnRenameLeft(object sender, RoutedEventArgs _)
    {
        if (sender is TextBox { Tag: SessionRow { IsRenaming: true } row } field)
        {
            Rename(row, field.Text);
        }
    }

    private void Rename(SessionRow row, string title)
    {
        row.IsRenaming = false;
        if (Context is { } context && !string.Equals(title.Trim(), row.Title, StringComparison.Ordinal))
        {
            Faults.Run(() => context.Shell.Care.RenameAsync(row.SessionId, title));
        }
    }

    private void OnRowMenuOpening(object sender, object _)
    {
        if (Context is { } context && sender is MenuFlyout { Target: FrameworkElement { Tag: SessionRow row } anchor } menu)
        {
            menu.Items.Clear();
            SessionActions.Fill(menu, row.Item, context, "sidebar.options.", anchor);
        }
    }
}
