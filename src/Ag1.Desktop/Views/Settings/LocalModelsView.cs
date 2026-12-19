using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Models → Local models (LocalModels-v11): "Add a model file…" and "Download a model" beside the title; the lead and this PC in one
/// quiet line; "Download a model" opened in place with the recommended list and a field for a Hugging Face repository; "Your models"
/// in one thin frame; "Downloading" with the live bar. A <c>.gguf</c> dropped anywhere on the page is added where it lies. Loading,
/// empty, failed and offline each have their own designed state.
/// </summary>
internal sealed class LocalModelsView : UserControl, ISettingsTopicView
{
    private readonly SettingsPage _frame;
    private bool _refreshQueued;
    private readonly StackPanel _page = new();
    private readonly TextBlock _machine = new() { Style = SettingsParts.Style("Ag1SettingsLine"), Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _note = new() { Style = SettingsParts.Style("Ag1TextInterface"), Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _catalog = new();
    private readonly CatalogSection _catalogSection;
    private readonly Border _modelsHeading = SettingsParts.Heading("Your models", first: true);
    private readonly TextBlock _startNote = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), Margin = new Thickness(8, 0, 8, 8), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly StackPanel _models = new();
    private readonly StackPanel _downloads = new();
    private readonly StackPanel _serverSlot = new();
    private LocalServerSection? _server;
    private readonly TextBlock _dropHint = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), Margin = new Thickness(8, 8, 8, 0), Text = "Drop a .gguf file anywhere on this page to add it. It is used where it lies; nothing is copied." };
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly Button _addFile = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Add a model file…" };
    private readonly Button _download = new() { Style = SettingsParts.Style("Ag1SettingsPrimary"), Content = "Download a model" };
    private ShellContext? _context;
    private LocalModelsViewModel? _model;

    public LocalModelsView(SettingsPage frame)
    {
        _frame = frame;
        _catalogSection = new CatalogSection(_catalog, () => _modelsHeading.Style = SettingsParts.Style(_model is { Catalog.IsOpen: true } ? "Ag1SettingsSection" : "Ag1SettingsFirstSection"));
        _page.Children.Add(SettingsParts.Lead("Models that run on this PC. Nothing you write to them leaves your computer."));
        _page.Children.Add(_machine);
        _page.Children.Add(_note);
        _page.Children.Add(_catalog);
        _page.Children.Add(_modelsHeading);
        _page.Children.Add(_startNote);
        _page.Children.Add(_models);
        _page.Children.Add(_dropHint);
        _page.Children.Add(_serverSlot);
        _page.Children.Add(_downloads);
        Content = _page;
        _actions.Children.Add(_addFile);
        _actions.Children.Add(_download);
        AutomationProperties.SetAutomationId(_addFile, "localmodels.add");
        AutomationProperties.SetName(_addFile, "Add a model file: choose a .gguf file on this PC; it is used where it lies");
        AutomationProperties.SetAutomationId(_download, "localmodels.download");
        AutomationProperties.SetName(_download, "Download a model: show the recommended models and their fit on this PC");
        AutomationProperties.SetAutomationId(_machine, "localmodels.machine");
        AutomationProperties.SetLiveSetting(_note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_note, "localmodels.note");
        AutomationProperties.SetLiveSetting(_startNote, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_startNote, "localmodels.start");
        _addFile.Click += (_, _) => Faults.Run(PickAsync);
        _download.Click += (_, _) => Faults.Run(() => _model?.Catalog.ToggleAsync(CancellationToken.None) ?? Task.CompletedTask);
        AllowDrop = true;
        DragOver += OnDragOver;
        Drop += (_, args) => Faults.Run(() => DroppedAsync(args.DataView));
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => _actions;

    public bool NeedsHost => true;

    public void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;

        // Whether the server AG1 started outlives it, and stopping it: the desktop's own, so shown whether or not a Host answers.
        _server = new LocalServerSection(new LocalServerSwitch(context.Preferences, static () => Hosting.LocalModelServer.State, Hosting.LocalModelServer.StopStarted));
        _serverSlot.Children.Clear();
        _serverSlot.Children.Add(_server.View);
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
        _server?.Refresh();
        return _model?.LoadAsync(CancellationToken.None) ?? Task.CompletedTask;
    }

    public void Left()
    {
        if (_model is { } model)
        {
            model.ClearNote();
            if (model.Catalog.IsOpen)
            {
                model.Catalog.IsOpen = false;
            }
        }
    }

    private void Follow()
    {
        LocalModelsViewModel? wanted = _context?.Shell.Settings?.Page(static (calls, ui) => new LocalModelsViewModel(calls, ui));
        if (ReferenceEquals(wanted, _model))
        {
            return;
        }

        if (_model is { } old)
        {
            old.PropertyChanged -= OnModelChanged;
            old.Models.CollectionChanged -= OnLibraryChanged;
            old.Downloads.CollectionChanged -= OnDownloadsChanged;
        }

        _model = wanted;
        if (wanted is not null)
        {
            wanted.Preferences = _context?.Preferences;
            wanted.Running = static () => Hosting.LocalModelServer.Running;
            wanted.PropertyChanged += OnModelChanged;
            wanted.Models.CollectionChanged += OnLibraryChanged;
            wanted.Downloads.CollectionChanged += OnDownloadsChanged;
            _catalogSection.Follow(wanted);
        }

        ShowAll();
    }

    private void OnLibraryChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) => ScheduleLibrary();

    private void OnDownloadsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) =>
        DispatcherQueue.TryEnqueue(ShowDownloads);

    // Clear and all subsequent adds are one library update. Build controls once
    // at the end of that update, so intermediate rows never take focus.
    private void ScheduleLibrary()
    {
        if (!_refreshQueued)
        {
            _refreshQueued = DispatcherQueue.TryEnqueue(() =>
            {
                _refreshQueued = false;
                ShowModels();
            });
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(LocalModelsViewModel.State))
        {
            ScheduleLibrary();
            return;
        }

        _ = DispatcherQueue.TryEnqueue(() => ApplyChange(args));
    }

    private void ApplyChange(PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(LocalModelsViewModel.Count):
                _frame.Recount();
                break;
            case nameof(LocalModelsViewModel.StartNote):
                ShowStartNote();
                break;
            case nameof(LocalModelsViewModel.Note) or nameof(LocalModelsViewModel.Machine):
                // Only the words change: the rows, and a field being typed in, stay as they are.
                SettingsParts.Dotted(_machine, _model is { Machine.Count: > 0 } shown ? ["This PC", .. shown.Machine] : []);
                _note.Text = _model?.Note ?? string.Empty;
                _note.Visibility = _note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                break;
            default:
                break;
        }
    }

    private void ShowAll()
    {
        if (_model is not { } model)
        {
            return;
        }

        SettingsParts.Dotted(_machine, model.Machine.Count == 0 ? [] : ["This PC", .. model.Machine]);
        _note.Text = model.Note;
        _note.Visibility = model.HasNote ? Visibility.Visible : Visibility.Collapsed;
        _addFile.IsEnabled = _download.IsEnabled = model.CanChange;
        _modelsHeading.Style = SettingsParts.Style(model.Catalog.IsOpen ? "Ag1SettingsSection" : "Ag1SettingsFirstSection");
        ShowStartNote();
        ShowModels();
        ShowDownloads();
    }

    /// <summary>What the page says of the local server's start when the rows do not say it plainly (D-P8-97): quiet, under the heading.</summary>
    private void ShowStartNote()
    {
        _startNote.Text = _model?.StartNote ?? string.Empty;
        _startNote.Visibility = _startNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The library in its frame, or the page's loading, empty or failed state in its place.</summary>
    private void ShowModels()
    {
        _models.Children.Clear();
        if (_model is not { } model)
        {
            return;
        }

        _dropHint.Visibility = model.IsReady && model.Models.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (model.IsLoading)
        {
            _models.Children.Add(SettingsStates.Loading("Reading your models and this PC…"));
        }
        else if (model.IsFailed)
        {
            _models.Children.Add(SettingsStates.Failed(model.Problem, () => Faults.Run(() => model.LoadAsync(CancellationToken.None))));
        }
        else if (model.Models.Count == 0)
        {
            _models.Children.Add(SettingsStates.Empty(
                "No models yet",
                "Add a .gguf model file you already have, drop one on this page, or download a recommended one. A file is used where it lies; nothing is copied.",
                "localmodels.empty",
                SettingsSection.Of("models.local")!.Icon,
                model.CanChange && !model.Catalog.IsOpen ? "Download a model" : null,
                () => Faults.Run(() => model.Catalog.ToggleAsync(CancellationToken.None))));
        }
        else
        {
            Border frame = SettingsParts.Frame(model.Models.Select(row => (UIElement)new LocalModelRowView(row, model)));
            AutomationProperties.SetAutomationId(frame, "localmodels.list");
            AutomationProperties.SetName(frame, "Your models");
            _models.Children.Add(frame);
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
        AutomationProperties.SetAutomationId(frame, "localmodels.downloads");
        AutomationProperties.SetName(frame, "Downloading");
        _downloads.Children.Add(frame);
    }

    /// <summary>The Windows file picker for a <c>.gguf</c> file, started in the models folder's library.</summary>
    private async Task PickAsync()
    {
        if (_model is not { } model || _context is not { } context)
        {
            return;
        }

        var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary, CommitButtonText = "Add" };
        picker.FileTypeFilter.Add(".gguf");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, context.Commands.Handle);
        IReadOnlyList<StorageFile> files = await picker.PickMultipleFilesAsync();
        if (files.Count > 0)
        {
            await model.AddAsync([.. files.Select(static file => file.Path)], CancellationToken.None).ConfigureAwait(true);
        }
    }

    private void OnDragOver(object sender, DragEventArgs args)
    {
        if (_model is { CanChange: true } && args.DataView.Contains(StandardDataFormats.StorageItems))
        {
            args.AcceptedOperation = DataPackageOperation.Link;
            args.DragUIOverride.Caption = "Add to your models";
            args.DragUIOverride.IsGlyphVisible = false;
        }
    }

    private async Task DroppedAsync(DataPackageView data)
    {
        if (_model is not { } model || !data.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        IReadOnlyList<IStorageItem> items = await data.GetStorageItemsAsync();
        await model.AddAsync([.. items.OfType<StorageFile>().Select(static file => file.Path)], CancellationToken.None).ConfigureAwait(true);
    }
}
