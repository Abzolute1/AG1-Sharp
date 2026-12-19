using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Folders and tools → Workspaces: "Grant a folder…" beside the title; the lead; "Your folders" in one thin frame, each with its name, its
/// path in mono and Revoke; a grant's progress in words while it runs. Loading, empty, failed and offline each have their designed state;
/// a window that is not the owner's says why it changes nothing. Every change only asks the Host, which confirms it in the approval sheet.
/// </summary>
internal sealed class FoldersView : UserControl, ISettingsTopicView
{
    private readonly StackPanel _page = new();
    private readonly TextBlock _readOnly = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _note = new() { Style = SettingsParts.Style("Ag1TextInterface"), Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly ProgressRing _activity = new() { Width = 16, Height = 16, IsActive = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _progress = new() { Visibility = Visibility.Collapsed, Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _progressWords = new() { Style = SettingsParts.Style("Ag1SettingsLine"), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _list = new();
    private readonly Button _grant = new() { Style = SettingsParts.Style("Ag1SettingsPrimary"), Content = "Grant a folder…" };
    private readonly TextBlock _projects = new();
    private readonly Button _projectsDefault = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Use the default" };
    private ShellContext? _context;
    private FoldersViewModel? _model;

    public FoldersView()
    {
        _page.Children.Add(SettingsParts.Lead(FoldersViewModel.Lead));
        _page.Children.Add(_readOnly);
        _page.Children.Add(_note);
        _progress.Children.Add(_activity);
        _progress.Children.Add(_progressWords);
        _page.Children.Add(_progress);
        _page.Children.Add(SettingsParts.Heading("Your folders", first: true));
        _page.Children.Add(_list);
        _page.Children.Add(Projects());
        Content = _page;
        AutomationProperties.SetAutomationId(_grant, "workspaces.grant");
        AutomationProperties.SetName(_grant, "Grant a folder as a workspace; the background service will ask you to confirm");
        AutomationProperties.SetAutomationId(_note, "workspaces.note");
        AutomationProperties.SetLiveSetting(_note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_progressWords, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _grant.Click += (_, _) => Faults.Run(GrantAsync);
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => _grant;

    public bool NeedsHost => true;

    public void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        context.Preferences.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(Presentation.Design.DisplayPreferences.ProjectsFolder), StringComparison.Ordinal))
            {
                ShowProjects();
            }
        };
        ShowProjects();
        context.Shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(Presentation.Shell.ShellViewModel.Settings), StringComparison.Ordinal))
            {
                Follow();
            }
        };
        Follow();
    }

    public Task ShowAsync(string page)
    {
        Follow();
        return _model?.LoadAsync(CancellationToken.None) ?? Task.CompletedTask;
    }

    public void Left() => _model?.ClearNote();

    private void Follow()
    {
        FoldersViewModel? wanted = _context?.Shell.Settings?.Page(static (calls, ui) => new FoldersViewModel(calls, ui));
        if (ReferenceEquals(wanted, _model))
        {
            return;
        }

        if (_model is { } old)
        {
            old.PropertyChanged -= OnModelChanged;
        }

        _model = wanted;
        if (wanted is not null)
        {
            wanted.PropertyChanged += OnModelChanged;
            wanted.Workspaces.CollectionChanged += (_, _) => DispatcherQueue.TryEnqueue(ShowList);
        }

        ShowWords();
        ShowList();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (args.PropertyName is nameof(FoldersViewModel.State))
        {
            ShowList();
        }

        ShowWords();
    });

    private void ShowWords()
    {
        _activity.IsActive = _model?.IsGranting == true;
        _progress.Visibility = _activity.IsActive ? Visibility.Visible : Visibility.Collapsed;
        if (_model is not { } model)
        {
            _grant.IsEnabled = false;
            _readOnly.Visibility = _note.Visibility = Visibility.Collapsed;
            return;
        }

        _readOnly.Text = model.ReadOnlyWords;
        _readOnly.Visibility = model.ReadOnlyWords.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _note.Text = model.Note;
        _note.Visibility = model.HasNote && !model.IsGranting ? Visibility.Visible : Visibility.Collapsed;
        _progressWords.Text = model.Progress.Length > 0 ? model.Progress : "Waiting for you to confirm…";
        _grant.IsEnabled = model.CanChange && !model.IsGranting;
        foreach (Button revoke in Revokes())
        {
            revoke.IsEnabled = model.CanChange && !model.IsGranting;
        }
    }

    private IEnumerable<Button> Revokes() =>
        _list.Children.OfType<Border>().Select(static frame => frame.Child).OfType<StackPanel>().SelectMany(static rows => rows.Children.OfType<Grid>()).SelectMany(static row => row.Children.OfType<Button>());

    private void ShowList()
    {
        _list.Children.Clear();
        if (_model is not { } model)
        {
            return;
        }

        if (model.IsLoading)
        {
            _list.Children.Add(SettingsStates.Loading("Reading your folders…"));
        }
        else if (model.IsFailed)
        {
            _list.Children.Add(SettingsStates.Failed(model.Problem, () => Faults.Run(() => model.LoadAsync(CancellationToken.None))));
        }
        else if (model.Workspaces.Count == 0)
        {
            _list.Children.Add(SettingsStates.Empty(
                "No folder yet",
                "Grant a folder, such as a project you work on, and the agent can read and change files in it. Nothing outside it is reachable.",
                "workspaces.empty",
                SettingsSection.Of("workspaces")!.Icon));
        }
        else
        {
            Border frame = SettingsParts.Frame(model.Workspaces.Select(row => (UIElement)Row(row, model)));
            AutomationProperties.SetAutomationId(frame, "workspaces.list");
            AutomationProperties.SetName(frame, "Your folders");
            _list.Children.Add(frame);
        }
    }

    private static Grid Row(WorkspaceRow row, FoldersViewModel model)
    {
        var line = new Grid { MinHeight = 60, Padding = new Thickness(16, 8, 16, 8), ColumnSpacing = 12 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = row.Name, Style = SettingsParts.Style("Ag1SettingsName"), TextWrapping = TextWrapping.Wrap });
        words.Children.Add(new TextBlock { Text = row.RootPath, Style = SettingsParts.Style("Ag1TextCodeSmall"), Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        line.Children.Add(words);
        var revoke = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Revoke…", IsEnabled = row.CanRevoke && !model.IsGranting, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(revoke, row.RevokeId);
        AutomationProperties.SetName(revoke, row.RevokeName);
        revoke.Click += (_, _) => Faults.Run(() => model.RevokeAsync(row, CancellationToken.None));
        Grid.SetColumn(revoke, 1);
        line.Children.Add(revoke);
        return line;
    }

    /// <summary>
    /// "New projects" (plan revision 150): where the composer's New project makes a project's folder, the default in the user's Documents
    /// until they choose another. Choosing one grants nothing: only a project's own folder is granted, when the user makes it.
    /// </summary>
    private StackPanel Projects()
    {
        var change = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Change…" };
        AutomationProperties.SetAutomationId(change, "workspaces.projects.change");
        AutomationProperties.SetName(change, "Change the folder new projects are made in");
        AutomationProperties.SetAutomationId(_projectsDefault, "workspaces.projects.default");
        AutomationProperties.SetName(_projectsDefault, "Make new projects in the default folder again");
        AutomationProperties.SetAutomationId(_projects, "workspaces.projects.folder");
        change.Click += (_, _) => Faults.Run(ChangeProjectsAsync);
        _projectsDefault.Click += (_, _) =>
        {
            if (_context is { } context)
            {
                context.Preferences.ProjectsFolder = string.Empty;
            }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(_projectsDefault);
        buttons.Children.Add(change);
        return SettingsParts.Group("New projects", SettingsParts.Setting("Where new projects are made", _projects, buttons));
    }

    private void ShowProjects()
    {
        string chosen = _context?.Preferences.ProjectsFolder ?? string.Empty;
        _projects.Text = ProjectFolders.Parent(chosen) + (chosen.Length == 0 ? " (the default; made with the first project)" : string.Empty);
        _projectsDefault.Visibility = chosen.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Picks the folder new projects are made in; it is only remembered here, never granted.</summary>
    private async Task ChangeProjectsAsync()
    {
        if (_context is not { } context)
        {
            return;
        }

        var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary, CommitButtonText = "Make projects here" };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, context.Commands.Handle);
        if (await picker.PickSingleFolderAsync() is { } folder && Presentation.Design.DisplayPreferences.IsProjectsFolder(folder.Path))
        {
            context.Preferences.ProjectsFolder = folder.Path;
        }
    }

    /// <summary>Picks a folder and asks the Host to grant it; the Host asks in the approval sheet.</summary>
    private async Task GrantAsync()
    {
        if (_context is not { } context || _model is not { } model)
        {
            return;
        }

        var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary, CommitButtonText = "Grant" };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, context.Commands.Handle);
        if (await picker.PickSingleFolderAsync() is { } folder)
        {
            await model.GrantAsync(folder.Path, CancellationToken.None).ConfigureAwait(true);
        }
    }
}
