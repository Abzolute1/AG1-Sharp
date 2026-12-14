using System.ComponentModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Views;
using Microsoft.UI.Xaml;

namespace Ag1.Desktop;

/// <summary>
/// When the start shows (2026-12-12): with a model a session could use (<see cref="FirstRunStep.Start"/>), connected, no session open and
/// no page over the main region. New session and a folder's "New session in this folder" lead to it instead of making an empty session;
/// the first send makes the chat, in the folder carried here, or else as New session would (<see cref="NewSessions"/>).
/// </summary>
internal sealed class ChatStartPresenter
{
    private readonly ShellViewModel _shell;
    private readonly Navigation _nav;
    private readonly ChatStartView _view;
    private HostSetupBody? _setup;
    private string? _workspaceId;

    public ChatStartPresenter(ShellViewModel shell, Navigation nav, DisplayPreferences preferences, ChatStartView view, IUiDispatcher ui, Microsoft.UI.Xaml.Controls.TextBox composer)
    {
        (_shell, _nav, _view) = (shell, nav, view);
        Start = new ChatStart(new ShellChatOpening(shell, _ => NewSessions.ChosenFolderAsync(shell, preferences)), ui, Greeting.FileIn(SingleInstance.DataDirectory()), Clock(), history: GreetingHistory.Load(GreetingHistory.FileIn(SingleInstance.DataDirectory())));
        view.Attach(Start, () => Faults.Run(() => Start.SendAsync(CancellationToken.None)));
        shell.PropertyChanged += OnChanged;
        nav.PropertyChanged += OnChanged;

        // Words the opened chat did not take go back in its composer, where its own line says why; elsewhere, back in the start's box.
        Start.Returned += (_, returned) =>
        {
            if (string.Equals(_shell.Conversation?.SessionId, returned.SessionId, StringComparison.Ordinal) && composer.Text.Length == 0)
            {
                composer.Text = returned.Text;
                composer.SelectionStart = returned.Text.Length;
            }
            else if (Start.Text.Length == 0)
            {
                Start.Text = returned.Text;
            }
        };
    }

    /// <summary>The start's state.</summary>
    internal ChatStart Start { get; }

    /// <summary>What the Host said of its setup: the start is wanted when it has a model a session could use.</summary>
    internal void Use(HostSetupBody? setup, int sessions)
    {
        _setup = FirstRun.Of(setup, sessions) == FirstRunStep.Start ? setup : null;
        Settle();
    }

    /// <summary>Leads to the start, in <paramref name="workspaceId"/>'s folder when given; false when the start is not wanted.</summary>
    internal bool Open(string? workspaceId)
    {
        if (_setup is null)
        {
            return false;
        }

        _workspaceId = workspaceId;
        _shell.SelectedSession = null;
        _nav.Show(string.Empty);
        Settle();
        _view.FocusBox();
        return true;
    }

    /// <summary>The clock the greeting reads: the system's, or in a debug build the hour <c>AG1S_DESKTOP_START_HOUR</c> names, for the pictures.</summary>
    private static TimeProvider Clock()
    {
#if DEBUG
        if (int.TryParse(Environment.GetEnvironmentVariable("AG1S_DESKTOP_START_HOUR"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int hour) && hour is >= 0 and < 24)
        {
            return new HourClock(hour);
        }
#endif
        return TimeProvider.System;
    }

    /// <summary>The name of <paramref name="workspaceId"/>'s folder, as the sidebar shows it; null when it is not known.</summary>
    private string? FolderName(string? workspaceId) =>
        workspaceId is null ? null
        : _shell.WorkspacesPage?.Workspaces.FirstOrDefault(row => string.Equals(row.WorkspaceId, workspaceId, StringComparison.Ordinal))?.Name
            ?? _shell.Sessions.FirstOrDefault(session => string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal) && session.WorkspaceName.Length > 0)?.WorkspaceName;

    private void OnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ShellViewModel.State) or nameof(ShellViewModel.SelectedSession) or nameof(Navigation.Page))
        {
            Settle();
        }
    }

    private void Settle()
    {
        bool shown = _setup is not null && _shell.State == ConnectionState.Connected && _shell.SelectedSession is null && _nav.Page.Length == 0;
        if (shown)
        {
            bool fresh = !Start.IsShown;
            Start.Show(_setup!.DefaultModel, _shell.Sessions.Count, _workspaceId, FolderName(_workspaceId));
            _view.Visibility = Visibility.Visible;
            if (fresh)
            {
                _view.FocusBox();
            }
        }
        else
        {
            Start.Hide();
            _workspaceId = null;
            _view.Visibility = Visibility.Collapsed;
        }
    }
}
