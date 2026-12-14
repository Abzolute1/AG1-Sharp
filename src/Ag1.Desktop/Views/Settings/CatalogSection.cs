using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// "Download a model", opened in place above the library: the recommended models in one frame, each with its fit on this PC before
/// anything is fetched; then a field for a Hugging Face repository or link, whose GGUF files are listed the same way. Nothing is fetched
/// until Download is pressed on one; where it goes is said.
/// </summary>
internal sealed class CatalogSection
{
    private readonly StackPanel _host;
    private readonly Action _opened;
    private ModelCatalog? _catalog;

    public CatalogSection(StackPanel host, Action opened)
    {
        (_host, _opened) = (host, opened);
    }

    /// <summary>Follows <paramref name="models"/>' catalog.</summary>
    public void Follow(LocalModelsViewModel models)
    {
        ArgumentNullException.ThrowIfNull(models);
        if (_catalog is { } old)
        {
            old.PropertyChanged -= OnChanged;
        }

        _catalog = models.Catalog;
        _catalog.PropertyChanged += OnChanged;
        _catalog.Recommended.CollectionChanged += (_, _) => _host.DispatcherQueue.TryEnqueue(() => Show(models));
        _catalog.Resolved.CollectionChanged += (_, _) => _host.DispatcherQueue.TryEnqueue(() => Show(models));
        Models = models;
        Show(models);
    }

    private LocalModelsViewModel? Models { get; set; }

    private void OnChanged(object? sender, PropertyChangedEventArgs args) => _host.DispatcherQueue.TryEnqueue(() =>
    {
        if (Models is { } models)
        {
            Show(models);
        }

        if (string.Equals(args.PropertyName, nameof(ModelCatalog.IsOpen), StringComparison.Ordinal))
        {
            _opened();
        }
    });

    private void LookUp()
    {
        if (_catalog is { } catalog)
        {
            Faults.Run(() => catalog.ResolveAsync(CancellationToken.None));
        }
    }

    private void Show(LocalModelsViewModel models)
    {
        ModelCatalog catalog = models.Catalog;
        _host.Children.Clear();
        if (!catalog.IsOpen)
        {
            return;
        }

        _host.Children.Add(SettingsParts.Heading("Download a model", first: true));
        _host.Children.Add(new TextBlock
        {
            Text = "Recommended for this PC, from their original publishers. Whether each fits is known before anything is fetched." + (catalog.Folder.Length > 0 ? " Downloads go to " + catalog.Folder + "." : string.Empty),
            Style = SettingsParts.Style("Ag1SettingsHelp"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0),
        });
        if (catalog.IsReading && catalog.Recommended.Count == 0)
        {
            _host.Children.Add(SettingsStates.Loading("Reading the recommended models…"));
        }
        else if (catalog.Recommended.Count > 0)
        {
            _host.Children.Add(Frame(catalog.Recommended, models, "localmodels.catalog", "Recommended models"));
        }

        var label = new TextBlock { Text = "Or name a model on Hugging Face", Style = SettingsParts.Style("Ag1SettingsLabel"), Margin = new Thickness(0, 24, 0, 8) };
        _host.Children.Add(label);
        var field = new Grid { ColumnSpacing = 8, MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // Made anew each time, holding what was typed: the catalog keeps it, never this view.
        var reference = new TextBox { Style = SettingsParts.Style("Ag1SettingsTextBox"), PlaceholderText = "Qwen/Qwen3-8B-GGUF, or a link to a repository or a file", MinWidth = 0, Text = catalog.Reference };
        AutomationProperties.SetAutomationId(reference, "localmodels.reference");
        AutomationProperties.SetName(reference, "A Hugging Face repository or link");
        reference.TextChanged += (_, _) => catalog.Reference = reference.Text;
        reference.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter)
            {
                args.Handled = true;
                LookUp();
            }
        };
        var lookUp = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Look up", IsEnabled = models.CanChange && !catalog.IsReading };
        AutomationProperties.SetAutomationId(lookUp, "localmodels.reference.lookup");
        AutomationProperties.SetName(lookUp, "Look up the GGUF files of that repository and whether each fits this PC");
        lookUp.Click += (_, _) => LookUp();
        field.Children.Add(reference);
        Grid.SetColumn(lookUp, 1);
        field.Children.Add(lookUp);
        _host.Children.Add(field);
        _host.Children.Add(new TextBlock { Text = "Only GGUF files are listed. Models that need you to sign in on Hugging Face are not offered yet.", Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap });
        if (catalog.HasProblem)
        {
            var problem = new TextBlock { Text = catalog.Problem, Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
            AutomationProperties.SetAutomationId(problem, "localmodels.reference.problem");
            AutomationProperties.SetLiveSetting(problem, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            _host.Children.Add(problem);
        }

        if (catalog.HasResolved)
        {
            _host.Children.Add(new TextBlock { Text = catalog.Repository, Style = SettingsParts.Style("Ag1SettingsLine"), Margin = new Thickness(0, 16, 0, 0) });
            _host.Children.Add(Frame(catalog.Resolved, models, "localmodels.resolved", "Files of " + catalog.Repository));
        }
    }

    private static Border Frame(IEnumerable<CatalogRow> rows, LocalModelsViewModel models, string id, string name)
    {
        Border frame = SettingsParts.Frame(rows.Select(row => (UIElement)new CatalogRowView(row, models.CanChange, shown => models.Catalog.DownloadAsync(shown, CancellationToken.None))));
        AutomationProperties.SetAutomationId(frame, id);
        AutomationProperties.SetName(frame, name);
        return frame;
    }
}
