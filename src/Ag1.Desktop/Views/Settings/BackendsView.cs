using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Local models → Backends: "Add a backend folder…" and "Download llama.cpp" beside the group's label; the lead; "Download llama.cpp" opened in place
/// with its plan; "Installed" with the backends side by side in one thin frame, each opening in place; "Downloading" with the same live
/// row as Local models. Loading, empty, failed and offline each have their own designed state; a window that is not the owner's says
/// why its controls are off.
/// </summary>
internal sealed class BackendsView : UserControl, ISettingsTopicView
{
    private readonly StackPanel _page = new();
    private readonly TextBlock _refusal = new() { Style = SettingsParts.Style("Ag1SettingsLine"), Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _note = new() { Style = SettingsParts.Style("Ag1TextInterface"), Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _plan = new();
    private readonly LlamaPlanSection _planSection;
    private readonly Border _heading = SettingsParts.Heading("Backends", first: true);
    private readonly StackPanel _backends = new();
    private readonly StackPanel _downloads = new();
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly Button _add = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Add a backend folder…" };
    private readonly Button _download = new() { Style = SettingsParts.Style("Ag1SettingsPrimary"), Content = "Download llama.cpp" };
    private ShellContext? _context;
    private BackendsViewModel? _model;

    public BackendsView()
    {
        _planSection = new LlamaPlanSection(_plan, () => _heading.Style = SettingsParts.Style(_model is { Planner.IsOpen: true } ? "Ag1SettingsSection" : "Ag1SettingsFirstSection"));
        _page.Children.Add(SettingsParts.Lead(BackendsViewModel.Lead));
        _page.Children.Add(_refusal);
        _page.Children.Add(_note);
        _page.Children.Add(_plan);
        var head = new Grid { ColumnSpacing = 8 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(_heading);
        _actions.VerticalAlignment = VerticalAlignment.Bottom;
        _actions.Margin = new Thickness(0, 0, 0, 4);
        Grid.SetColumn(_actions, 1);
        head.Children.Add(_actions);
        _page.Children.Add(head);
        _page.Children.Add(_backends);
        _page.Children.Add(_downloads);
        Content = _page;
        _actions.Children.Add(_add);
        _actions.Children.Add(_download);
        AutomationProperties.SetAutomationId(_add, "backends.add");
        AutomationProperties.SetName(_add, "Add a backend folder: choose a folder that holds llama-server.exe; it is used where it lies");
        AutomationProperties.SetAutomationId(_download, "backends.download");
        AutomationProperties.SetName(_download, "Download llama.cpp: show the build for this PC before anything is fetched");
        AutomationProperties.SetAutomationId(_note, "backends.note");
        AutomationProperties.SetLiveSetting(_note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_refusal, "backends.refusal");
        _add.Click += (_, _) => Faults.Run(PickAsync);
        _download.Click += (_, _) => Faults.Run(() => _model?.Planner.ToggleAsync(CancellationToken.None) ?? Task.CompletedTask);
    }

    public FrameworkElement View => this;

    /// <summary>The icon of its empty state: a chip.</summary>
    public const string Icon = "M4.5,3 H11.5 A1.5,1.5 0 0 1 13,4.5 V11.5 A1.5,1.5 0 0 1 11.5,13 H4.5 A1.5,1.5 0 0 1 3,11.5 V4.5 A1.5,1.5 0 0 1 4.5,3 Z M6,6 H10 V10 H6 Z M6,1.5 V3 M10,1.5 V3 M6,13 V14.5 M10,13 V14.5 M1.5,6 H3 M1.5,10 H3 M13,6 H14.5 M13,10 H14.5";

    /// <summary>None: its actions stand at its group's label, under Local models' own.</summary>
    public UIElement? TitleActions => null;

    public bool NeedsHost => true;

    public void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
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

    public void Left()
    {
        if (_model is { } model)
        {
            model.ClearNote();
            if (model.Planner.IsOpen)
            {
                model.Planner.IsOpen = false;
            }

            foreach (BackendRow row in model.Backends)
            {
                row.IsRemoving = false;
            }
        }
    }

    private void Follow()
    {
        BackendsViewModel? wanted = _context?.Shell.Settings?.Page(static (calls, ui) => new BackendsViewModel(calls, ui));
        if (ReferenceEquals(wanted, _model))
        {
            return;
        }

        if (_model is { } old)
        {
            old.PropertyChanged -= OnModelChanged;
            old.Backends.CollectionChanged -= OnBackendsChanged;
            old.Downloads.CollectionChanged -= OnDownloadsChanged;
        }

        _model = wanted;
        if (wanted is not null)
        {
            wanted.PropertyChanged += OnModelChanged;
            wanted.Backends.CollectionChanged += OnBackendsChanged;
            wanted.Downloads.CollectionChanged += OnDownloadsChanged;
            _planSection.Follow(wanted);
        }

        ShowAll();
    }

    private void OnBackendsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) => DispatcherQueue.TryEnqueue(ShowBackends);

    private void OnDownloadsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) => DispatcherQueue.TryEnqueue(ShowDownloads);

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        switch (args.PropertyName)
        {
            case nameof(BackendsViewModel.State):
                ShowBackends();
                break;
            case nameof(BackendsViewModel.Note):
                ShowNote();
                break;
            default:
                break;
        }
    });

    private void ShowAll()
    {
        if (_model is not { } model)
        {
            return;
        }

        _add.IsEnabled = _download.IsEnabled = model.CanChange;
        _refusal.Text = model.Refusal;
        _refusal.Visibility = model.Refusal.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _heading.Style = SettingsParts.Style(model.Planner.IsOpen ? "Ag1SettingsSection" : "Ag1SettingsFirstSection");
        ShowNote();
        ShowBackends();
        ShowDownloads();
    }

    private void ShowNote()
    {
        _note.Text = _model?.Note ?? string.Empty;
        _note.Visibility = _note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The backends in their frame, or the page's loading, empty or failed state in its place.</summary>
    private void ShowBackends()
    {
        _backends.Children.Clear();
        if (_model is not { } model)
        {
            return;
        }

        _heading.Visibility = model.IsFailed ? Visibility.Collapsed : Visibility.Visible;
        if (model.IsLoading)
        {
            _backends.Children.Add(SettingsStates.Loading("Reading your backends…"));
        }
        else if (model.IsFailed)
        {
            _backends.Children.Add(SettingsStates.Failed(model.Problem, () => Faults.Run(() => model.LoadAsync(CancellationToken.None))));
        }
        else if (model.Backends.Count == 0)
        {
            _backends.Children.Add(SettingsStates.Empty(
                "No backend yet",
                "A backend is the llama.cpp program that runs your local models. Download the build for this PC, or add a folder that already holds llama-server.exe; that folder is used where it lies.",
                "backends.empty",
                BackendsView.Icon));
        }
        else
        {
            Border frame = SettingsParts.Frame(model.Backends.Select(row => (UIElement)new BackendRowView(row, model)));
            AutomationProperties.SetAutomationId(frame, "backends.list");
            AutomationProperties.SetName(frame, "Installed backends");
            _backends.Children.Add(frame);
        }
    }

    private void ShowDownloads()
    {
        _downloads.Children.Clear();
        if (_model is not { HasDownloads: true } model)
        {
            return;
        }

        _downloads.Children.Add(SettingsParts.Heading("Downloading"));
        Border frame = SettingsParts.Frame(model.Downloads.Select(row => (UIElement)new DownloadRowView(row, model.CanChange, shown => model.PauseOrResumeAsync(shown, CancellationToken.None), shown => model.CancelAsync(shown, CancellationToken.None))));
        AutomationProperties.SetAutomationId(frame, "backends.downloads");
        AutomationProperties.SetName(frame, "Downloading");
        _downloads.Children.Add(frame);
    }

    /// <summary>The Windows folder picker, for a folder that holds <c>llama-server.exe</c>.</summary>
    private async Task PickAsync()
    {
        if (_model is not { } model || _context is not { } context)
        {
            return;
        }

        var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder, CommitButtonText = "Add this folder" };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, context.Commands.Handle);
        Windows.Storage.StorageFolder? folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            await model.AddAsync(folder.Path, CancellationToken.None).ConfigureAwait(true);
        }
    }
}
