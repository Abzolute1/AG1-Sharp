using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Connections → MCP servers: "Add a server" beside the title; the lead; "Add a server" opened in place; "Your servers" in one thin frame,
/// each opening in place; "Turned off" apart. Loading, empty (what an MCP server is, in one sentence), failed and offline each have their
/// designed state; a window that is not the owner's says why it changes nothing.
/// </summary>
internal sealed class McpServersView : UserControl, ISettingsTopicView
{
    private readonly StackPanel _page = new();
    private readonly TextBlock _readOnly = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _note = new() { Style = SettingsParts.Style("Ag1TextInterface"), Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _formHost = new();
    private readonly Border _listHeading = SettingsParts.Heading("Your servers", first: true);
    private readonly StackPanel _list = new();
    private readonly StackPanel _off = new();
    private readonly Button _addButton = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Add manually" };
    private ShellContext? _context;
    private McpServersViewModel? _model;
    private McpAddFormView? _form;

    public McpServersView()
    {
        _page.Children.Add(SettingsParts.Lead("Servers give the agent extra tools. A program runs contained on this PC with no internet; an address is reached only through AG1 Sharp."));
        _page.Children.Add(_readOnly);
        _page.Children.Add(_note);
        _page.Children.Add(_formHost);
        _page.Children.Add(_listHeading);
        _page.Children.Add(_list);
        _page.Children.Add(_off);
        Content = _page;
        AutomationProperties.SetAutomationId(_addButton, "mcp.add");
        AutomationProperties.SetName(_addButton, "Add a server manually: a program on this PC or an address");
        AutomationProperties.SetAutomationId(_note, "mcp.note");
        AutomationProperties.SetLiveSetting(_note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _addButton.Click += (_, _) => _model?.ToggleForm();
    }

    public FrameworkElement View => this;

    /// <summary>The directory's methods for a server row: turning it off or on, and its update; null leaves them out.</summary>
    internal McpCatalogViewModel? Catalog { get; set; }

    /// <summary>How many servers are added, for the Installed tab; zero before the list is read.</summary>
    internal int Count => _model is { } model ? model.Servers.Count + model.TurnedOff.Count : 0;

    /// <summary>Raised when the list shown changed, so the tab's count follows.</summary>
    internal event EventHandler? Listed;

    public UIElement? TitleActions => _addButton;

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
        _form?.Forget();
        if (_model is { } model)
        {
            model.ClearNote();
            if (model.Form.IsOpen)
            {
                model.ToggleForm();
            }

            foreach (McpServerRow row in model.Servers.Concat(model.TurnedOff))
            {
                row.IsRemoving = false;
            }
        }
    }

    private void Follow()
    {
        McpServersViewModel? wanted = _context?.Shell.Settings?.Page(static (calls, ui) => new McpServersViewModel(calls, ui));
        if (ReferenceEquals(wanted, _model))
        {
            return;
        }

        if (_model is { } old)
        {
            old.PropertyChanged -= OnModelChanged;
            old.Form.PropertyChanged -= OnFormChanged;
        }

        _model = wanted;
        _formHost.Children.Clear();
        _form = null;
        if (wanted is not null)
        {
            wanted.PropertyChanged += OnModelChanged;
            wanted.Form.PropertyChanged += OnFormChanged;
            wanted.Servers.CollectionChanged += (_, _) => DispatcherQueue.TryEnqueue(ShowList);
            wanted.TurnedOff.CollectionChanged += (_, _) => DispatcherQueue.TryEnqueue(ShowList);
        }

        ShowAll();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        switch (args.PropertyName)
        {
            case nameof(McpServersViewModel.State):
                ShowList();
                break;
            case nameof(McpServersViewModel.Note):
                ShowWords();
                break;
            default:
                break;
        }
    });

    private void OnFormChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(McpAddForm.IsOpen) or nameof(McpAddForm.IsBusy) or nameof(McpAddForm.IsTesting))
        {
            DispatcherQueue.TryEnqueue(ShowForm);
        }
    }

    private void ShowAll()
    {
        ShowWords();
        ShowForm();
        ShowList();
    }

    private void ShowWords()
    {
        if (_model is not { } model)
        {
            return;
        }

        _readOnly.Text = model.ReadOnlyWords;
        _readOnly.Visibility = model.ReadOnlyWords.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _note.Text = model.Note;
        _note.Visibility = model.HasNote ? Visibility.Visible : Visibility.Collapsed;
        _addButton.IsEnabled = model.CanChange && !model.Form.IsBusy && !model.Form.IsTesting;
    }

    /// <summary>"Add a server" in place when open; made once per page, so what is typed in it stays while it is open.</summary>
    private void ShowForm()
    {
        if (_model is not { } model)
        {
            return;
        }

        if (model.Form.IsOpen && _form is null)
        {
            _form = new McpAddFormView(model, PickAsync);
            _formHost.Children.Add(SettingsParts.Heading("Add a server", first: true));
            _formHost.Children.Add(_form);
        }
        else if (!model.Form.IsOpen && _form is not null)
        {
            _form.Forget();
            _formHost.Children.Clear();
            _form = null;
        }

        _listHeading.Style = SettingsParts.Style(model.Form.IsOpen ? "Ag1SettingsSection" : "Ag1SettingsFirstSection");
        _addButton.IsEnabled = model.CanChange && !model.Form.IsBusy && !model.Form.IsTesting;
        _addButton.Content = model.Form.IsOpen ? "Close" : "Add manually";
        AutomationProperties.SetName(_addButton, model.Form.IsOpen ? "Close Add a server" : "Add a server manually: a program on this PC or an address");
    }

    /// <summary>The servers in their frame, or the page's loading, empty or failed state in its place; those turned off apart.</summary>
    private void ShowList()
    {
        _list.Children.Clear();
        _off.Children.Clear();
        Listed?.Invoke(this, EventArgs.Empty);
        if (_model is not { } model)
        {
            return;
        }

        if (model.IsLoading)
        {
            _list.Children.Add(SettingsStates.Loading("Reading your servers…"));
        }
        else if (model.IsFailed)
        {
            _list.Children.Add(SettingsStates.Failed(model.Problem, () => Faults.Run(() => model.LoadAsync(CancellationToken.None))));
        }
        else if (model.Servers.Count == 0)
        {
            _list.Children.Add(SettingsStates.Empty(
                "No servers yet",
                McpServersViewModel.WhatItIs + (model.CanChange ? " Add one with Add manually." : string.Empty),
                "mcp.empty",
                SettingsSection.Of("connections")!.Icon));
        }
        else
        {
            _list.Children.Add(Frame(model.Servers, model, "mcp.list", "Your servers"));
        }

        if (model.TurnedOff.Count > 0 && !model.IsLoading && !model.IsFailed)
        {
            _off.Children.Add(SettingsParts.Heading("Turned off"));
            _off.Children.Add(new TextBlock { Text = "Turned off by you, or changed since you added them, so nothing starts them. Open one to turn it on or add it again.", Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 8, 8) });
            _off.Children.Add(Frame(model.TurnedOff, model, "mcp.off", "Turned off"));
        }
    }

    private Border Frame(IEnumerable<McpServerRow> rows, McpServersViewModel model, string id, string name)
    {
        Border frame = SettingsParts.Frame(rows.Select(row => (UIElement)new McpServerRowView(row, model, Catalog)));
        AutomationProperties.SetAutomationId(frame, id);
        AutomationProperties.SetName(frame, name);
        return frame;
    }

    /// <summary>The Windows file picker for the server's program.</summary>
    private async Task<string?> PickAsync()
    {
        if (_context is not { } context)
        {
            return null;
        }

        var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder, CommitButtonText = "Choose" };
        picker.FileTypeFilter.Add(".exe");
        picker.FileTypeFilter.Add(".cmd");
        picker.FileTypeFilter.Add(".bat");
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, context.Commands.Handle);
        StorageFile? file = await picker.PickSingleFileAsync();
        return file?.Path;
    }
}
