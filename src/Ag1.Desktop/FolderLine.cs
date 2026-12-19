using System.ComponentModel;
using Ag1.Desktop.Menus;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop;

/// <summary>
/// The folder line above the composer (plan revision 150; the owner's of 2026-12-04): while the open chat has no turn, a folder glyph,
/// the folder's name and its path muted beside it, plain words on the composer's own surface; a click, Enter or Space opens
/// <see cref="FolderChooser"/>. Under it, one quiet line says what became of a choice, asks once more about a large folder, or offers a
/// folder the message names, with one action. From the chat's first turn the line goes: the session panel's Environment says where the
/// chat works, and a second line there would be noise. What happens is <see cref="FolderChooserModel"/>'s.
/// </summary>
internal sealed class FolderLine
{
    private const string FolderIcon = "M2,4.5 H6 L7.5,6 H14 V12.5 H2 Z";
    private static readonly double[] Chevron = [3, 4.5, 6, 7.5, 9, 4.5];
    private readonly ShellContext _context;
    private readonly TextBox _composer;
    private readonly Func<IReadOnlyList<string>, Task> _attach;
    private readonly Button _line = new() { Style = Resource<Style>("Ag1WorkLineButton"), FontSize = 13, Padding = new Thickness(4), Margin = new Thickness(4, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _name = Words("Ag1TextUi", "Ag1SoftForegroundBrush");
    private readonly TextBlock _path = Words("Ag1TextCaption", "Ag1SubtleForegroundBrush");
    private readonly Grid _noteRow = new() { ColumnSpacing = 8, Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _note = Words("Ag1TextCaption", "Ag1MutedForegroundBrush");
    private readonly Button _action = new() { Style = Resource<Style>("Ag1ChipButton"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _dismiss = new() { Style = Resource<Style>("Ag1SmallIconButton"), VerticalAlignment = VerticalAlignment.Center };
    private readonly FolderChooser _chooser = new();
    private readonly Task<BroadPlaces> _places = Task.Run(static () => BroadPlaces.ForCurrentUser(SingleInstance.DataDirectory(), AppContext.BaseDirectory));
    private FolderChooserModel? _model;
    private ConversationViewModel? _conversation;
    private string? _movingFrom;
    private string? _destination;

    public FolderLine(ShellContext context, Panel slot, TextBox composer, Func<IReadOnlyList<string>, Task> attach)
    {
        ArgumentNullException.ThrowIfNull(slot);
        (_context, _composer, _attach) = (context, composer, attach);
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        content.Children.Add(SettingsNav.Icon(FolderIcon, 16));
        _path.MaxWidth = 460;
        content.Children.Add(_name);
        content.Children.Add(_path);
        content.Children.Add(MenuRow.Glyph(Chevron, 12, "Ag1SubtleForegroundBrush", 1.3));
        _line.Content = content;
        AutomationProperties.SetAutomationId(_line, "composer.folder");
        _note.TextWrapping = TextWrapping.Wrap;
        _note.IsTextSelectionEnabled = true;
        AutomationProperties.SetAutomationId(_note, "composer.folder.note");
        AutomationProperties.SetLiveSetting(_note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_action, "composer.folder.action");
        AutomationProperties.SetAutomationId(_dismiss, "composer.folder.dismiss");
        AutomationProperties.SetName(_dismiss, "Dismiss this line");
        ToolTipService.SetToolTip(_dismiss, "Dismiss");
        Microsoft.UI.Xaml.Shapes.Path cross = SettingsNav.Icon("M2,2 L8,8 M8,2 L2,8", 10);
        cross.Stretch = Stretch.Uniform;
        cross.Stroke = Resource<Brush>("Ag1SubtleForegroundBrush");
        _dismiss.Content = cross;
        _noteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _noteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _noteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _noteRow.Children.Add(_note);
        Grid.SetColumn(_action, 1);
        Grid.SetColumn(_dismiss, 2);
        _noteRow.Children.Add(_action);
        _noteRow.Children.Add(_dismiss);
        slot.Children.Add(_line);
        slot.Children.Add(_noteRow);
        _line.Click += (_, _) => Faults.Run(OpenAsync);
        _action.Click += (_, _) => Faults.Run(async () => await LandAsync(m => m.ActAsync(Typed, CancellationToken.None)).ConfigureAwait(true));
        _dismiss.Click += (_, _) => _model?.Clear();
        _chooser.Picked = choice => Faults.Run(() => PickAsync(choice));
        _chooser.Command = command => Faults.Run(command == FolderCommand.OpenFolder ? OpenFolderAsync : NewProjectAsync);
        _composer.TextChanged += (_, _) => Read();
        context.Shell.PropertyChanged += OnShellChanged;
        Follow();
    }

    /// <summary>The open session while it can still change folder: blank, open, and without a turn.</summary>
    private SessionItem? Openable =>
        _context.Shell is { State: ConnectionState.Connected, SelectedSession: { IsBlank: true, IsClosed: false } session, Conversation: { Turns.Count: 0 } live }
        && string.Equals(live.SessionId, session.SessionId, StringComparison.Ordinal) ? session : null;

    private static TextBlock Words(string style, string brush) => new()
    {
        Style = Resource<Style>(style),
        Foreground = Resource<Brush>(brush),
        TextWrapping = TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static T Resource<T>(string key) => (T)Application.Current.Resources[key];

    private string Typed() => _composer.Text;

    private void OnShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ShellViewModel.SelectedSession) or nameof(ShellViewModel.Conversation) or nameof(ShellViewModel.State) or null)
        {
            _line.DispatcherQueue.TryEnqueue(Follow);
        }
    }

    /// <summary>Follows the open session: the line names its folder while it can change, and is gone once it cannot.</summary>
    private void Follow()
    {
        if (!ReferenceEquals(_conversation, _context.Shell.Conversation))
        {
            if (_conversation is { } left)
            {
                left.Turns.CollectionChanged -= OnTurns;
            }

            _conversation = _context.Shell.Conversation;
            if (_conversation is { } opened)
            {
                opened.Turns.CollectionChanged += OnTurns;
            }
        }

        SessionItem? session = Openable;
        _line.Visibility = session is null ? Visibility.Collapsed : Visibility.Visible;
        if (session is not null)
        {
            string name = session.IsChat ? WorkspaceChoices.ChatsName : session.WorkspaceName.Length > 0 ? session.WorkspaceName : Presentation.Pages.WorkspaceRow.NameOf(session.WorkspacePath);
            _name.Text = name;
            _path.Text = session.WorkspacePath;
            ToolTipService.SetToolTip(_line, session.WorkspacePath);
            AutomationProperties.SetName(_line, "This chat works in " + name + (session.WorkspacePath.Length > 0 ? ", " + session.WorkspacePath : string.Empty) + ". Choose another folder");
        }

        // An offer is read again against this session's folder; what a choice said stays until dismissed or the next choice.
        Read();
        Show();
    }

    private void OnTurns(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) => _line.DispatcherQueue.TryEnqueue(Follow);

    /// <summary>The message changed: the model reads it for a folder once the typing pauses.</summary>
    private void Read()
    {
        if (Openable is { } session && _model is { } model)
        {
            model.Typed(_composer.Text, session.WorkspacePath);
        }
        else if (Openable is not null && _composer.Text.Length > 0)
        {
            Faults.Run(async () =>
            {
                _ = await ModelAsync().ConfigureAwait(true);
                Read();
            });
        }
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
            _model = new FolderChooserModel(new ShellFolderCalls(() => _context.Shell.Settings, ChangeFolderAsync), places, new Hosting.DispatcherQueueUi(_line.DispatcherQueue), TimeProvider.System);
            _model.PropertyChanged += (_, _) => Show();
        }

        return _model;
    }

    /// <summary>The line under the folder line, as the model says it.</summary>
    private void Show()
    {
        FolderChooserModel? model = _model;
        bool shown = model is { Note.Length: > 0 } && (Openable is not null || model.IsBusy);
        _noteRow.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        _note.Text = model?.Note ?? string.Empty;
        _action.Content = model?.Action ?? string.Empty;
        _action.Visibility = model is { Action.Length: > 0, IsBusy: false } ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_action, model is { Offered.Length: > 0 } offering ? "Work in " + offering.Offered + " instead" : model?.Action ?? string.Empty);
        _dismiss.Visibility = model is { IsBusy: false } ? Visibility.Visible : Visibility.Collapsed;
        _line.IsEnabled = model is not { IsBusy: true };
    }

    /// <summary>The line's click: the chooser, with the folders read again and the open chat's folder checked.</summary>
    private async Task OpenAsync()
    {
        if (Openable is not { } session || _chooser.IsOpen)
        {
            return;
        }

        FolderChooserModel model = await ModelAsync().ConfigureAwait(true);
        model.Clear();
        IReadOnlyList<WorkspaceChoice> choices = await model.ChoicesAsync([.. _context.Shell.Sessions], CancellationToken.None).ConfigureAwait(true);
        if (Openable is { } current && string.Equals(current.SessionId, session.SessionId, StringComparison.Ordinal))
        {
            _chooser.Open(_line, choices, session.WorkspacePath);
        }
    }

    private Task PickAsync(WorkspaceChoice choice) =>
        Openable is { } session && choice.Is(session.WorkspacePath) ? Task.CompletedTask : LandAsync(m => m.ChooseAsync(choice, Typed, CancellationToken.None));

    private Task ChoosePathAsync(string path) => LandAsync(m => m.ChoosePathAsync(path, Typed, CancellationToken.None));

    /// <summary>"Open a folder…": Windows' own folder picker, then the folder as any other choice.</summary>
    private async Task OpenFolderAsync()
    {
        var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary, CommitButtonText = "Work here" };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _context.Commands.Handle);
        if (await picker.PickSingleFolderAsync() is { } folder)
        {
            await ChoosePathAsync(folder.Path).ConfigureAwait(true);
        }
    }

    /// <summary>"New project…": the dialog makes the project's folder, or hands over to the folder picker.</summary>
    private async Task NewProjectAsync()
    {
        BroadPlaces places = await _places.ConfigureAwait(true);
        (string? folder, bool pick) = await NewProjectDialog.ShowAsync(_line.XamlRoot, ProjectFolders.Parent(_context.Preferences.ProjectsFolder), places).ConfigureAwait(true);
        if (pick)
        {
            await OpenFolderAsync().ConfigureAwait(true);
        }
        else if (folder is not null)
        {
            await ChoosePathAsync(folder).ConfigureAwait(true);
        }
    }

    private async Task ChangeFolderAsync(string? workspaceId, CancellationToken cancellationToken)
    {
        if (_movingFrom is { } source)
        {
            _destination = await _context.Shell.ChangeFolderAsync(source, workspaceId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Only a successful move to the requested chat can carry the draft. Recheck every file by its original absolute path.</summary>
    private async Task LandAsync(Func<FolderChooserModel, Task<string?>> choose)
    {
        if (_movingFrom is not null || Openable is not { } source || _context.Shell.Conversation is not { } before)
        {
            return;
        }

        _movingFrom = source.SessionId;
        try
        {
            FolderChooserModel model = await ModelAsync().ConfigureAwait(true);
            if (await choose(model).ConfigureAwait(true) is null || _destination is not { } target
                || Openable is not { } opened || !string.Equals(opened.SessionId, target, StringComparison.Ordinal))
            {
                return;
            }

            ComposerDrafts drafts = _context.Shell.Drafts;
            if (drafts.MoveToFolder(source.SessionId, target, _composer.Text) is not { } carried)
            {
                return;
            }

            _composer.Text = carried;
            _composer.SelectionStart = carried.Length;
            AttachedFile[] files = [.. before.Attachments.Items.Where(static file => !file.IsPasted && !file.IsMockup)];
            if (files.Length > 0)
            {
                await _attach([.. files.Select(static file => file.FullPath)]).ConfigureAwait(true);
                drafts.ConfirmMovedFiles(source.SessionId, target, files);
            }

            if (string.Equals(_context.Shell.Conversation?.SessionId, target, StringComparison.Ordinal))
            {
                _ = _composer.Focus(FocusState.Programmatic);
            }
        }
        finally
        {
            _movingFrom = null;
            _destination = null;
        }
    }
}
