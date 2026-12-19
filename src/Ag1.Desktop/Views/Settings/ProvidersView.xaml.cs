using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Models → Providers (Settings-v11). A key's field is a password box: its value is read once when Save or Enter sends it, the box is
/// emptied before the Host answers, and every box is emptied when the topic is left. Nothing here keeps, logs or copies a key.
/// </summary>
internal sealed partial class ProvidersView : UserControl, ISettingsTopicView
{
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly Button _custom = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Custom server" };
    private ShellContext? _context;
    private ProvidersViewModel? _providers;

    private void OnProviderSize(object sender, SizeChangedEventArgs args) => ProviderLayout.Header((Grid)sender, args.NewSize.Width);
    private void OnFieldSize(object sender, SizeChangedEventArgs args) => ProviderLayout.Fields((Grid)sender, args.NewSize.Width);

    public ProvidersView()
    {
        InitializeComponent();
        var add = new Button { Style = SettingsParts.Style("Ag1SettingsPrimary"), Content = "Add provider" };
        AutomationProperties.SetAutomationId(add, "models.add-provider");
        AutomationProperties.SetAutomationId(_custom, "models.custom-server");
        add.Click += (_, _) => OpenProviders();
        _custom.Click += (_, _) => OpenServer();
        _actions.Children.Add(_custom);
        _actions.Children.Add(add);
        OthersButton.Click += (_, _) => ToggleOthers();
        AddressSave.Click += (_, _) => SendAddress();
        AddressBox.TextChanged += (_, _) => UpdateServerAction();
        AddressBox.TextChanging += (_, _) =>
        {
            if (AddressKey.Password.Length > 0)
            {
                AddressKey.Password = string.Empty;
                _providers?.AddressEdited(keyCleared: true);
            }
            else if (AddressBox.Text.Length > 0)
            {
                _providers?.AddressEdited(keyCleared: false);
            }
        };
        AddressKey.GotFocus += (_, _) => _providers?.ClearAddressNote();
        AddressKey.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter)
            {
                args.Handled = true;
                SendAddress();
            }
        };
    }

    public FrameworkElement View => this;

    /// <summary>Whether the connected providers are listed here; on Models their keys stand at the head of their groups instead.</summary>
    public bool ShowsConnected { get; set; } = true;

    public UIElement? TitleActions => _actions;

    public event EventHandler? RosterChanged;

    internal ProvidersViewModel? DirectoryModel => _providers;

    /// <summary>Also raised on the first successful read, whichever half of Models loaded first.</summary>
    internal event EventHandler? KeysRead;

    /// <summary>Identify the row to reveal when Save moves it from Add provider to its model group.</summary>
    internal event EventHandler<KeyAddedEventArgs>? KeyAdded;

    internal sealed class KeyAddedEventArgs(string providerId) : EventArgs
    {
        public string ProviderId { get; } = providerId;
    }

    internal void ShowRemoved(ProviderRow provider)
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (IsLoaded && IsVisibleInTree() && provider.CanAdd && _providers?.OtherRows.Contains(provider) == true)
            {
                OpenProviders();
            }
        });
    }

    public void OpenProviders() =>
        AddHeading.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.05, AnimationDesired = Motion.Enabled });

    private void OpenServer()
    {
        if (OthersPart.Visibility != Visibility.Visible)
        {
            ToggleOthers();
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsLoaded && IsVisibleInTree() && OthersPart.Visibility == Visibility.Visible && AddressBox.IsEnabled)
            {
                // Measure the newly expanded rows before scrolling. Target the complete form
                // so the address, optional key, save action and any feedback stay together.
                ServerForm.UpdateLayout();
                _ = AddressBox.Focus(FocusState.Programmatic);
                ServerForm.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5, AnimationDesired = false });
            }
        });
    }

    private bool IsVisibleInTree()
    {
        for (DependencyObject? parent = this; parent is not null; parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent))
        {
            if (parent is UIElement { Visibility: Visibility.Collapsed })
            {
                return false;
            }
        }

        return true;
    }

    public bool NeedsHost => true;

    public void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        context.Shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(ShellViewModel.ModelsPage), StringComparison.Ordinal))
            {
                Follow();
            }
        };
        Follow();
    }

    public Task ShowAsync(string page) => _providers?.LoadAsync(CancellationToken.None) ?? Task.CompletedTask;

    public void Left()
    {
        foreach (PasswordBox box in Boxes(this))
        {
            box.Password = string.Empty;
        }

        _providers?.ClearAddressNote();
        _providers?.CloseAll();
        AddressBox.Text = string.Empty;
    }

    private void Follow()
    {
        // The gallery's scripted providers (a debug build's AG1S_DESKTOP_SAMPLES), made once; the Host's otherwise.
        ProvidersViewModel? wanted = SettingsHost.UseSamples
            ? _providers ?? new ProvidersViewModel(new SampleProviderDirectory(), new Hosting.DispatcherQueueUi(DispatcherQueue))
            : _context?.Shell.ModelsPage?.Providers;
        if (ReferenceEquals(_providers, wanted))
        {
            return;
        }

        if (_providers is { } old)
        {
            old.PropertyChanged -= OnProvidersChanged;
            old.RosterChanged -= OnRosterChanged;
            old.ConnectedRows.CollectionChanged -= OnRowsChanged;
            old.OtherRows.CollectionChanged -= OnRowsChanged;
        }

        _providers = wanted;
        if (_providers is { } providers)
        {
            providers.PropertyChanged += OnProvidersChanged;
            providers.RosterChanged += OnRosterChanged;
            providers.ConnectedRows.CollectionChanged += OnRowsChanged;
            providers.OtherRows.CollectionChanged += OnRowsChanged;
        }

        Show();
    }

    private void OnRosterChanged(object? sender, EventArgs args) => RosterChanged?.Invoke(this, EventArgs.Empty);

    private void OnRowsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) => Show();

    private void OnProvidersChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.Equals(args.PropertyName, nameof(ProvidersViewModel.HasConnected), StringComparison.Ordinal))
        {
            KeysRead?.Invoke(this, EventArgs.Empty);
        }

        DispatcherQueue.TryEnqueue(Show);
    }

    /// <summary>Puts the Host's rows in their frames and the page's words in place.</summary>
    private void Show()
    {
        if (_providers is not { } providers)
        {
            return;
        }

        foreach (UIElement action in _actions.Children)
        {
            action.Visibility = providers.CanChange ? Visibility.Visible : Visibility.Collapsed;
        }
        _custom.IsEnabled = !providers.AddressBusy;
        ProviderRow[] connected = [.. providers.ConnectedRows.Where(row => ShowsConnected || row.Info.NeedsAddress)];
        Same(ConnectedList, connected);
        ConnectedPart.Visibility = connected.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AddHeading.Style = SettingsParts.Style(providers.HasConnected ? "Ag1SettingsSection" : "Ag1SettingsFirstSection");
        Same(AddList, providers.MainToAdd);
        Same(OthersList, providers.OthersToAdd);
        ListNote.Text = providers.ListNote;
        ListNote.Visibility = providers.ListNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Problem.Text = providers.Problem;
        Problem.Visibility = providers.Problem.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AddressNote.Text = providers.AddressNote;
        AddressNote.Visibility = providers.AddressNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateServerAction();
        AddressSave.IsEnabled = AddressBox.IsEnabled = AddressKey.IsEnabled = !providers.AddressBusy && providers.CanChange;
        OthersButton.IsEnabled = providers.CanChange && !providers.AddressBusy;
    }

    /// <summary>Gives <paramref name="list"/> <paramref name="rows"/> unless it shows the same rows already, so an open field is kept.</summary>
    private static void Same(ItemsControl list, IEnumerable<ProviderRow> rows)
    {
        ProviderRow[] wanted = [.. rows];
        if (list.ItemsSource is not IEnumerable<ProviderRow> shown || !shown.SequenceEqual(wanted))
        {
            list.ItemsSource = wanted;
        }
    }

    private void ToggleOthers()
    {
        bool open = OthersPart.Visibility != Visibility.Visible;
        if (!open)
        {
            _providers?.ClearAddressNote();
            foreach (PasswordBox box in Boxes(OthersPart))
            {
                box.Password = string.Empty;
            }
        }

        OthersPart.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        OthersButton.Content = open ? "Close" : "Add…";
    }

    private void OnOpen(object sender, RoutedEventArgs _)
    {
        if (sender is FrameworkElement { Tag: ProviderRow row })
        {
            foreach (PasswordBox box in Boxes(this))
            {
                if (box.Tag is ProviderRow other && !ReferenceEquals(row, other))
                {
                    box.Password = string.Empty;
                }
            }

            _providers?.Open(row);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs _)
    {
        if (sender is FrameworkElement { Tag: ProviderRow row, Parent: Panel line } && line.Children.OfType<PasswordBox>().FirstOrDefault() is { } box)
        {
            box.Password = string.Empty;
            row.IsOpen = false;
            row.Note = string.Empty;
        }
    }

    private void OnRemove(object sender, RoutedEventArgs _)
    {
        if (sender is FrameworkElement { Tag: ProviderRow row } && _providers is { } providers)
        {
            Faults.Run(() => providers.RemoveAsync(row, CancellationToken.None));
        }
    }

    private void OnSave(object sender, RoutedEventArgs _)
    {
        if (sender is FrameworkElement { Tag: ProviderRow row, Parent: Panel line } && line.Children.OfType<PasswordBox>().FirstOrDefault() is { } box)
        {
            Send(row, box);
        }
    }

    private void OnKeyBoxKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == Windows.System.VirtualKey.Enter && sender is PasswordBox { Tag: ProviderRow row } box)
        {
            args.Handled = true;
            Send(row, box);
        }
    }

    /// <summary>A mark that could not be read gives way to the provider's letter.</summary>
    private void OnMarkFailed(object sender, ExceptionRoutedEventArgs _)
    {
        if (sender is Image { Parent: Grid slot } image)
        {
            image.Visibility = Visibility.Collapsed;
            foreach (Border tile in slot.Children.OfType<Border>())
            {
                tile.Visibility = Visibility.Visible;
            }
        }
    }

    /// <summary>Reads the key once, empties the box at once, and sends it; the key is held only by this call until it is sent.</summary>
    private void Send(ProviderRow row, PasswordBox box)
    {
        if (_providers is not { } providers || row.IsBusy)
        {
            return;
        }

        string key = box.Password;
        box.Password = string.Empty;
        Faults.Run(async () =>
        {
            if (await providers.SaveAsync(row, key, CancellationToken.None).ConfigureAwait(true)
                && ReferenceEquals(_providers, providers) && IsLoaded && IsVisibleInTree())
            {
                KeyAdded?.Invoke(this, new KeyAddedEventArgs(row.Id));
            }
        });
    }

    private void UpdateServerAction()
    {
        bool updating = _providers?.ServerAt(AddressBox.Text) is not null;
        AddressSave.Content = updating ? "Update server…" : "Add server";
        AutomationProperties.SetName(AddressSave, updating ? "Review changes to this server's key" : "Check the server and add it");
    }

    private void SendAddress()
    {
        if (_providers is not { } providers || providers.AddressBusy)
        {
            return;
        }

        string address = AddressBox.Text;
        Faults.Run(async () =>
        {
            ProviderRow? existing = providers.ServerAt(address);
            if (existing is not null)
            {
                string keyEffect = string.IsNullOrWhiteSpace(AddressKey.Password)
                    ? "The API key field is blank. The saved key will be removed."
                    : "The new API key will replace the saved key.";
                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = "Update this server?",
                    Content = $"{existing.Info.ServerUrl} is already connected. {keyEffect} Other servers keep their own keys.",
                    PrimaryButtonText = "Check and update",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Close,
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary || !ReferenceEquals(_providers, providers))
                {
                    return;
                }
            }

            string key = AddressKey.Password;
            AddressKey.Password = string.Empty;
            if (await providers.SaveAddressAsync(address, key, existing?.Id, CancellationToken.None).ConfigureAwait(true))
            {
                AddressBox.Text = string.Empty;
            }
        });
    }

    private static IEnumerable<PasswordBox> Boxes(DependencyObject root)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            if (child is PasswordBox box)
            {
                yield return box;
            }

            foreach (PasswordBox inner in Boxes(child))
            {
                yield return inner;
            }
        }
    }
}
