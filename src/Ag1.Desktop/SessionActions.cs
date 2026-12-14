using System.Runtime.InteropServices;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Ag1.Desktop;

/// <summary>
/// What can be done to a session (v11, stage C; the Host's session labels of 2026-12-03), from its row's menu, the top bar's title menu
/// and the palette alike: rename in place, pin and unpin, archive and restore, close, and delete after one confirmation, each through
/// the Host; and the desktop's own Copy session id and Open workspace folder.
/// </summary>
internal static class SessionActions
{
    /// <summary>Adds to <paramref name="menu"/> the actions on <paramref name="session"/>; each item's id starts with <paramref name="prefix"/>.</summary>
    public static void Fill(MenuFlyout menu, SessionItem session, ShellContext context, string prefix, FrameworkElement anchor)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(context);
        SessionCare care = context.Shell.Care;
        string id = session.SessionId;
        if (session.IsPaused)
        {
            // Opening a paused session continues it; this is the way again when that was refused.
            menu.Items.Add(Item("Continue this session", prefix + "resume", () => Faults.Run(() => care.ResumeAsync(id))));
        }

        if (context.Shell.Groups.Find(id) is { } row)
        {
            menu.Items.Add(Item("Rename", prefix + "rename", () => row.IsRenaming = true));
        }

        menu.Items.Add(session.Facts.Pinned
            ? Item("Unpin", prefix + "unpin", () => Faults.Run(() => care.PinAsync(id, pinned: false)))
            : Item("Pin to the top", prefix + "pin", () => Faults.Run(() => care.PinAsync(id, pinned: true))));
        menu.Items.Add(session.Facts.Archived
            ? Item("Restore", prefix + "restore", () => Faults.Run(() => care.ArchiveAsync(id, archived: false)))
            : Item("Archive", prefix + "archive", () => Faults.Run(() => care.ArchiveAsync(id, archived: true))));
        if (!session.Facts.Archived && session.WorkspaceId.Length > 0)
        {
            string workspace = session.WorkspaceId;
            menu.Items.Add(Item("New session in this folder", prefix + "new-here", () => Faults.Run(() => NewSessions.StartInAsync(context, workspace))));
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Open the session record", prefix + "record", () =>
        {
            context.Nav.Open(session);
            context.Commands.OpenRecord("task");
        }));
        menu.Items.Add(Item("Copy the session ID", prefix + "copy-id", () => _ = Faults.Copy(session.SessionId)));
        if (session.WorkspacePath.Length > 0)
        {
            MenuFlyoutItem folder = Item("Open the folder", prefix + "open-folder", () => Faults.Run(() => OpenFolderAsync(session.WorkspacePath)));
            ToolTipService.SetToolTip(folder, session.WorkspacePath);
            menu.Items.Add(folder);
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        if (!session.IsClosed)
        {
            menu.Items.Add(Item("Close session…", prefix + "close", () => Confirm(session, context, anchor)));
        }

        menu.Items.Add(Item("Delete…", prefix + "delete", () => ConfirmDelete(session, context, anchor)));
    }

    /// <summary>
    /// The one confirmation before a session is deleted: it leaves every list for good; what is removed on disk is the record's to
    /// decide, by its retention setting, and the Host says so afterwards. Cancel has the keyboard.
    /// </summary>
    public static void ConfirmDelete(SessionItem session, ShellContext context, FrameworkElement anchor) => Ask(
        anchor,
        "Delete “" + session.Name + "”?",
        "It leaves every list for good. A turn it runs is stopped first. Its record is kept or removed as your retention setting says.",
        "Delete",
        "session.delete",
        () => Faults.Run(() => context.Shell.Care.DeleteAsync(session.SessionId)));

    /// <summary>
    /// Opens the workspace's folder in File Explorer; false when it is not a folder that exists or Windows did not open it. Only the
    /// folder the Host granted is ever opened, and only as a folder: nothing in it is run.
    /// </summary>
    public static async Task<bool> OpenFolderAsync(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path))
        {
            return false;
        }

        try
        {
            return await Windows.System.Launcher.LaunchFolderPathAsync(path);
        }
        catch (Exception refused) when (refused is COMException or UnauthorizedAccessException or ArgumentException or FileNotFoundException)
        {
            Faults.Record(refused, "launcher");
            return false;
        }
    }

    /// <summary>
    /// Asks before closing <paramref name="session"/>, in a small flyout at <paramref name="anchor"/>: a closed session keeps its
    /// history and takes no new messages, and cannot be opened for messages again.
    /// </summary>
    public static void Confirm(SessionItem session, ShellContext context, FrameworkElement anchor)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(context);
        Ask(
            anchor,
            "Close “" + session.Name + "”?",
            "It keeps its history, but takes no new messages. It cannot be opened for messages again.",
            "Close session",
            "session.close",
            () => Faults.Run(() => context.Shell.CloseSessionAsync(session.SessionId, CancellationToken.None)));
    }

    /// <summary>A small question at <paramref name="anchor"/>: a heading, one line, Cancel (which has the keyboard) and the action.</summary>
    private static void Ask(FrameworkElement anchor, string heading, string words, string action, string id, Action confirmed)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight, ShouldConstrainToRootBounds = true };
        var panel = new StackPanel { Spacing = 12, MaxWidth = 280 };
        panel.Children.Add(new TextBlock { Text = heading, Style = Style("Ag1TextUiMedium"), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = words, Style = Style("Ag1TextCaption"), TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", Style = Style("Ag1Button") };
        var close = new Button { Content = action, Style = Style("Ag1PrimaryButton") };
        AutomationProperties.SetAutomationId(cancel, id + ".cancel");
        AutomationProperties.SetName(cancel, "Cancel");
        AutomationProperties.SetAutomationId(close, id + ".confirm");
        AutomationProperties.SetName(close, action);
        cancel.Click += (_, _) => flyout.Hide();
        close.Click += (_, _) =>
        {
            flyout.Hide();
            confirmed();
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(close);
        panel.Children.Add(buttons);
        flyout.Content = panel;

        // Cancel is the default: Enter does not close a session by accident.
        flyout.Opened += (_, _) => cancel.Focus(FocusState.Programmatic);
        flyout.ShowAt(anchor);
    }

    private static MenuFlyoutItem Item(string text, string id, Action invoked)
    {
        var item = new MenuFlyoutItem { Text = text };
        AutomationProperties.SetAutomationId(item, id);
        AutomationProperties.SetName(item, text.TrimEnd('…'));
        item.Click += (_, _) => invoked();
        return item;
    }

    private static Style Style(string key) => (Style)Application.Current.Resources[key];
}
