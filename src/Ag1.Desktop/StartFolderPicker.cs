using System.ComponentModel;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Views;
using Microsoft.UI.Xaml;

namespace Ag1.Desktop;

/// <summary>
/// The project chooser on the empty-chat screen.  It deliberately shares the ordinary folder chooser and its grant path, but selecting
/// a folder only changes the destination of the chat about to be made: no empty session is created until the owner sends a message.
/// </summary>
internal sealed class StartFolderPicker
{
    private readonly ShellViewModel _shell;
    private readonly DisplayPreferences _preferences;
    private readonly IShellCommands _commands;
    private readonly ChatStart _start;
    private readonly FrameworkElement _view;
    private readonly Action<string?> _selected;
    private readonly FolderChooser _chooser = new();
    private readonly Task<BroadPlaces> _places = Task.Run(static () => BroadPlaces.ForCurrentUser(SingleInstance.DataDirectory(), AppContext.BaseDirectory));
    private FolderChooserModel? _model;

    public StartFolderPicker(ShellViewModel shell, DisplayPreferences preferences, IShellCommands commands, ChatStart start, FrameworkElement view, Action<string?> selected)
    {
        (_shell, _preferences, _commands, _start, _view, _selected) = (shell, preferences, commands, start, view, selected);
        _chooser.Picked = choice => Faults.Run(() => PickAsync(choice));
        _chooser.Command = command => Faults.Run(command == FolderCommand.OpenFolder ? OpenFolderAsync : NewProjectAsync);
    }

    /// <summary>Shows the granted projects and the two safe ways to choose another one.</summary>
    public async Task OpenAsync(FrameworkElement anchor, string? currentWorkspaceId)
    {
        if (_chooser.IsOpen)
        {
            return;
        }

        FolderChooserModel model = await ModelAsync().ConfigureAwait(true);
        model.Clear();
        IReadOnlyList<WorkspaceChoice> choices = await model.ChoicesAsync([.. _shell.Sessions], CancellationToken.None).ConfigureAwait(true);
        string current = choices.FirstOrDefault(choice => string.Equals(choice.WorkspaceId, currentWorkspaceId, StringComparison.Ordinal))?.RootPath ?? string.Empty;
        _chooser.Open(anchor, choices, current);
    }

    /// <summary>Uses the ordinary, non-project new-chat destination.</summary>
    public void UseThisComputer()
    {
        _model?.Clear();
        _selected(null);
    }

    private async Task PickAsync(WorkspaceChoice choice)
    {
        FolderChooserModel model = await ModelAsync().ConfigureAwait(true);
        model.Clear();
        _selected(choice.WorkspaceId);
    }

    /// <summary>Windows' folder picker followed by the same protected-folder and owner-grant checks as the session composer.</summary>
    private async Task OpenFolderAsync()
    {
        var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary, CommitButtonText = "Use this project" };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _commands.Handle);
        if (await picker.PickSingleFolderAsync() is { } folder)
        {
            await ChoosePathAsync(folder.Path).ConfigureAwait(true);
        }
    }

    /// <summary>Makes a project directory, or hands over to Windows' folder picker, then uses the usual grant checks.</summary>
    private async Task NewProjectAsync()
    {
        BroadPlaces places = await _places.ConfigureAwait(true);
        (string? folder, bool pick) = await NewProjectDialog.ShowAsync(_view.XamlRoot, ProjectFolders.Parent(_preferences.ProjectsFolder), places).ConfigureAwait(true);
        if (pick)
        {
            await OpenFolderAsync().ConfigureAwait(true);
        }
        else if (folder is not null)
        {
            await ChoosePathAsync(folder).ConfigureAwait(true);
        }
    }

    private async Task ChoosePathAsync(string path)
    {
        FolderChooserModel model = await ModelAsync().ConfigureAwait(true);
        _ = await model.ChoosePathAsync(path, () => _start.Text, CancellationToken.None).ConfigureAwait(true);
    }

    private async Task<FolderChooserModel> ModelAsync()
    {
        if (_model is { } made)
        {
            return made;
        }

        BroadPlaces places = await _places.ConfigureAwait(true);
        if (_model is null)
        {
            _model = new FolderChooserModel(new ShellFolderCalls(() => _shell.Settings, SelectAsync), places, new Hosting.DispatcherQueueUi(_view.DispatcherQueue), TimeProvider.System);
            _model.PropertyChanged += OnModelChanged;
        }

        return _model;
    }

    /// <summary>The model's normal "open" endpoint: retain the chosen project, leaving the chat unopened until Send.</summary>
    private Task SelectAsync(string? workspaceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _selected(workspaceId);
        return Task.CompletedTask;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(FolderChooserModel.Note) or nameof(FolderChooserModel.IsBusy))
        {
            _start.SetFolderNotice(_model is { Note.Length: > 0 } model ? model.Note : null);
        }
    }
}
