using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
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
    private ShellContext? _context;
    private ProvidersViewModel? _providers;

    public ProvidersView()
    {
        InitializeComponent();
        OthersButton.Click += (_, _) => ToggleOthers();
        AddressSave.Click += (_, _) => SendAddress();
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

    public UIElement? TitleActions => null;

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
        }

        _providers = wanted;
        if (_providers is { } providers)
        {
            providers.PropertyChanged += OnProvidersChanged;
            providers.ConnectedRows.CollectionChanged += (_, _) => Show();
            providers.OtherRows.CollectionChanged += (_, _) => Show();
        }

        Show();
    }

    private void OnProvidersChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(Show);

    /// <summary>Puts the Host's rows in their frames and the page's words in place.</summary>
    private void Show()
    {
        if (_providers is not { } providers)
        {
            return;
        }

        ConnectedList.ItemsSource = providers.ConnectedRows;
        ConnectedPart.Visibility = ShowsConnected && providers.HasConnected ? Visibility.Visible : Visibility.Collapsed;
        AddHeading.Style = SettingsParts.Style(providers.HasConnected ? "Ag1SettingsSection" : "Ag1SettingsFirstSection");
        Same(AddList, providers.MainToAdd);
        Same(OthersList, providers.OthersToAdd);
        ListNote.Text = providers.ListNote;
        ListNote.Visibility = providers.ListNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Problem.Text = providers.Problem;
        Problem.Visibility = providers.Problem.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AddressNote.Text = providers.AddressNote;
        AddressNote.Visibility = providers.AddressNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AddressSave.IsEnabled = !providers.AddressBusy && providers.CanChange;
        OthersButton.IsEnabled = providers.CanChange;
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
        OthersPart.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        OthersButton.Content = open ? "Close" : "Add…";
    }

    private void OnOpen(object sender, RoutedEventArgs _)
    {
        if (sender is FrameworkElement { Tag: ProviderRow row })
        {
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
        Faults.Run(() => providers.SaveAsync(row, key, CancellationToken.None));
    }

    private void SendAddress()
    {
        if (_providers is not { } providers || providers.AddressBusy)
        {
            return;
        }

        string key = AddressKey.Password;
        AddressKey.Password = string.Empty;
        string address = AddressBox.Text;
        Faults.Run(async () =>
        {
            if (await providers.SaveAddressAsync(address, key, CancellationToken.None).ConfigureAwait(true))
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
