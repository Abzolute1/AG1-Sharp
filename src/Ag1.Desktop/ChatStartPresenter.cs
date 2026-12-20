using System.ComponentModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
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
    private readonly DisplayPreferences _preferences;
    private readonly ShellViewModel _shell;
    private readonly Navigation _nav;
    private readonly ChatStartView _view;
    private readonly ComposerControls _controls;
    private readonly ShellChatOpening _opening;
    private readonly ComposerView _composer;
    private readonly StartFolderPicker _folders;
    private HostSetupBody? _setup;
    private string? _workspaceId;

    public ChatStartPresenter(ShellViewModel shell, Navigation nav, DisplayPreferences preferences, ChatStartView view, IUiDispatcher ui, IShellCommands commands, ComposerView composer)
    {
        _preferences = preferences;
        (_shell, _nav, _view) = (shell, nav, view);
        _composer = composer;
        _opening = new ShellChatOpening(shell, _ => NewSessions.ChosenFolderAsync(shell, preferences), () => preferences.ImagesForSend.ChatTool());
        Start = new ChatStart(_opening, ui, Greeting.FileIn(SingleInstance.DataDirectory()), Clock(), history: GreetingHistory.Load(GreetingHistory.FileIn(SingleInstance.DataDirectory())));
        _controls = new ComposerControls(shell, view.PickerParts, nav.Show);
        view.Images.Chat = OpenImageChatAsync;
        view.Images.OnChange = () =>
        {
            _view.ShowSetup(_view.NeedsModel);
            Settle();
        };
        _controls.IncludeImages(view.Images, preferences, SelectImage);
        _folders = new StartFolderPicker(shell, preferences, commands, Start, view, SelectWorkspace);
        view.Attach(Start, Send, () => Faults.Run(() => _folders.OpenAsync(view.ProjectPickerAnchor, _workspaceId)), _folders.UseThisComputer);
        shell.PropertyChanged += OnChanged;
        nav.PropertyChanged += OnChanged;

        // A failed first send belongs to the opened chat even after a switch.
        Start.Returned += (_, returned) => composer.ReturnDraft(returned.SessionId, returned.Text, returned.Picture);
    }

    /// <summary>The start's state.</summary>
    internal ChatStart Start { get; }

    internal bool NeedsModel => _view.NeedsModel && _view.Images.Editor is null;

    private void Send()
    {
        if (_view.ReadingPicture)
        {
            return;
        }

        if (_view.Images.Editor is { } image)
        {
            if (Start.Picture is null)
            {
                image.Send();
            }
            else if (!image.Busy)
            {
                Start.SetFolderNotice("The selected picture could not be opened for editing. Choose a different picture or remove it.");
            }

            return;
        }

        if (Start.Picture is not null && _controls.CurrentModel is { Vision: false } blind)
        {
            Start.SetFolderNotice(Contracts.Model.ImageWords.CannotSee(blind.Name));
            return;
        }

        if (NeedsModel)
        {
            if (!string.IsNullOrWhiteSpace(Start.Text))
            {
                _nav.Show("models");
            }

            return;
        }

        Faults.Run(() => Start.SendAsync(CancellationToken.None));
    }

    /// <summary>Show setup in place and keep the draft while the user chooses a provider.</summary>
    internal void Use(HostSetupBody? setup, int sessions)
    {
        _setup = FirstRun.Of(setup, sessions) == FirstRunStep.Nothing ? null : setup;
        _view.ShowSetup(_setup is { ModelReady: false, ModelsAvailable: 0 });
        _controls.RefreshModel();
        Settle();
    }

    /// <summary>Leads to the start, in <paramref name="workspaceId"/>'s folder when given; false when the start is not wanted.</summary>
    internal bool Open(string? workspaceId)
    {
        // A granted project can open directly in the session composer before the first model is configured.
        // Keep setup in place for a fresh profile, an image request or a draft waiting for a provider.
        bool emptyProject = workspaceId is not null && NeedsModel && Start.Text.Length == 0 && Start.Picture is null;
        if (_view.Images.Editor is null && (_setup is null || emptyProject))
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

    /// <summary>The owner may choose an image provider even without a text model.</summary>
    internal void Images() => SelectImage(cloud: false);

    private void SelectImage(bool cloud)
    {
        if (_shell.State != ConnectionState.Connected || _shell.SelectedSession is not null || Start.IsSending || _view.ReadingPicture)
        {
            return;
        }

        ImageEditorView editor = _view.Images.Begin(_shell, _preferences, cloud);
        if (Start.Picture is { } path)
        {
            Faults.Run(async () =>
            {
                bool loaded = await editor.LoadPathAsync(path).ConfigureAwait(true);
                if (ReferenceEquals(editor, _view.Images.Editor) && string.Equals(Start.Picture, path, StringComparison.Ordinal))
                {
                    if (loaded)
                    {
                        Start.Picture = null;
                        Start.SetFolderNotice(null);
                    }
                    else
                    {
                        editor.Leave();
                        Start.SetFolderNotice("Couldn’t prepare that picture for editing. Your original is still attached.");
                    }
                }
            });
        }

        _view.FocusBox();
    }

    private async Task<ConversationViewModel?> OpenImageChatAsync(ImageEditorView editor, CancellationToken token)
    {
        if (!ReferenceEquals(_view.Images.Editor, editor) || _shell.SelectedSession is not null || !Start.IsShown)
        {
            return null;
        }

        ConversationViewModel? conversation = await _opening.OpenForImageAsync(Start.WorkspaceId, token).ConfigureAwait(true);
        if (conversation is null)
        {
            throw new InvalidOperationException(_shell.Notice ?? "This chat could not be opened for images.");
        }

        if (_composer.ImageSessions?.TakeFrom(_view.Images, conversation) != true)
        {
            throw new InvalidOperationException("This chat already contains a draft. Your image prompt is still in New chat.");
        }

        return conversation;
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

    /// <summary>Retains a start-screen project without creating the session that will use it.</summary>
    private void SelectWorkspace(string? workspaceId)
    {
        _workspaceId = workspaceId;
        Settle();
    }

    private void Settle()
    {
        bool shown = (_setup is not null || _view.Images.Editor is not null) && _shell.State == ConnectionState.Connected && _shell.SelectedSession is null && _nav.Page.Length == 0;
        if (shown)
        {
            bool fresh = !Start.IsShown;
            _controls.RefreshModel();
            Start.Show(_setup?.DefaultModel, _shell.Sessions.Count, _workspaceId, FolderName(_workspaceId), _preferences.VaryGreetings);
            _view.Visibility = Visibility.Visible;
            if (fresh)
            {
                _view.FocusBox();
            }
        }
        else
        {
            Start.Hide();
            if (_shell.SelectedSession is not null || _shell.State != ConnectionState.Connected)
            {
                _workspaceId = null;
            }

            _view.Visibility = Visibility.Collapsed;
        }
    }
}
