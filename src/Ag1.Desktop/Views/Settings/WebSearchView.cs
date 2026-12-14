using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Connections → Web search (2026-12-03): what the agent's search, its page reading and the site icons use, as key-value rows; then the
/// choices the Host holds, each saved at once: the search, the region of results, where sites' icons come from; and the Brave Search
/// key and the Tavily key (2026-12-13), each pasted once into the vault and never shown again.
/// </summary>
internal sealed class WebSearchView : HostTopicView<WebSearchViewModel>
{
    private readonly PasswordBox _key = new() { Style = SettingsParts.Style("Ag1SettingsField"), Width = 260, PlaceholderText = "Paste your Brave Search key" };
    private readonly PasswordBox _tavilyKey = new() { Style = SettingsParts.Style("Ag1SettingsField"), Width = 260, PlaceholderText = "Paste your Tavily key" };
    private bool _showing;
    private ComboBox? _provider;
    private ComboBox? _region;
    private ComboBox? _icons;
    private TextBlock? _providerLine;
    private TextBlock? _iconsLine;
    private TextBlock? _keyLine;
    private Button? _remove;
    private TextBlock? _tavilyKeyLine;
    private Button? _tavilyRemove;

    public WebSearchView()
        : base(WebSearchFacts.Lead, "connections.web")
    {
        AutomationProperties.SetAutomationId(_key, "web.key");
        AutomationProperties.SetName(_key, "Brave Search key");
        AutomationProperties.SetAutomationId(_tavilyKey, "web.tavily.key");
        AutomationProperties.SetName(_tavilyKey, "Tavily key");
    }

    /// <inheritdoc />
    protected override string LoadingWords => "Reading the web search settings…";

    /// <inheritdoc />
    protected override WebSearchViewModel Make(ISettingsCalls calls, IUiDispatcher ui) => new(calls, ui);

    /// <inheritdoc />
    protected override void Fill(WebSearchViewModel model)
    {
        Body.Children.Add(SettingsParts.Heading("What it uses", first: true));
        int index = 0;
        Body.Children.Add(SettingsParts.Frame([.. WebSearchFacts.Uses.Select(use => (UIElement)SettingsParts.Fact(use.Key, use.Value, "web.fact." + index++))]));
        Body.Children.Add(SettingsParts.Foot(WebSearchFacts.Asking));

        Body.Children.Add(SettingsParts.Heading("Search"));
        _provider = Choice("web.provider", "Search", WebSearchViewModel.Providers, model.CanChange, 300, value => model.SetProviderAsync(value, CancellationToken.None));
        _providerLine = Line(model.ProviderLine);
        _region = Choice("web.region", "Region of results", model.Regions, model.CanChange, 300, value => model.SetRegionAsync(value, CancellationToken.None));
        Body.Children.Add(SettingsParts.Frame(
        [
            BehaviourParts.FormRow("Search with", _providerLine, _provider),
            BehaviourParts.FormRow("Region of results", Line("Results and news from this region and in its language come first."), _region),
        ]));

        Body.Children.Add(SettingsParts.Heading("Brave Search key"));
        _keyLine = Line(model.KeyLine);
        _remove = KeyRow(model.CanChange, model.HasKey, _key, _keyLine, "web.key", key => model.SetKeyAsync(key, CancellationToken.None), () => model.RemoveKeyAsync(CancellationToken.None));

        Body.Children.Add(SettingsParts.Heading("Tavily key"));
        _tavilyKeyLine = Line(model.TavilyKeyLine);
        _tavilyRemove = KeyRow(model.CanChange, model.HasTavilyKey, _tavilyKey, _tavilyKeyLine, "web.tavily.key", key => model.SetTavilyKeyAsync(key, CancellationToken.None), () => model.RemoveTavilyKeyAsync(CancellationToken.None));

        Body.Children.Add(SettingsParts.Heading("Site icons"));
        _iconsLine = Line(model.IconsLine);
        _icons = Choice("web.icons", "Site icons", WebSearchViewModel.IconSources, model.CanChange, 260, value => model.SetIconsAsync(value, CancellationToken.None));
        Body.Children.Add(SettingsParts.Frame([BehaviourParts.FormRow("Icons come from", _iconsLine, _icons)]));
        Select(model);
    }

    /// <inheritdoc />
    protected override void OnChanged(WebSearchViewModel model, string? property)
    {
        // Only the choices and their lines follow: the page is not rebuilt under the keyboard.
        if (property is nameof(WebSearchViewModel.Regions) && _region is { } region)
        {
            _showing = true;
            region.ItemsSource = model.Regions.Select(static choice => choice.Name).ToList();
            _showing = false;
        }

        Select(model);
        if (_providerLine is not null && _iconsLine is not null && _keyLine is not null && _remove is not null && _tavilyKeyLine is not null && _tavilyRemove is not null)
        {
            (_providerLine.Text, _iconsLine.Text, _keyLine.Text, _tavilyKeyLine.Text) = (model.ProviderLine, model.IconsLine, model.KeyLine, model.TavilyKeyLine);
            _remove.Visibility = model.HasKey ? Visibility.Visible : Visibility.Collapsed;
            _tavilyRemove.Visibility = model.HasTavilyKey ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static TextBlock Line(string words) => new() { Text = words, TextWrapping = TextWrapping.Wrap };

    /// <summary>A key's row: its line, its box, Save key and Remove (shown while a key is kept); answers Remove.</summary>
    private Button KeyRow(bool enabled, bool kept, PasswordBox box, TextBlock line, string id, Func<string, Task<bool>> save, Func<Task<bool>> remove)
    {
        var keep = new Button { Style = SettingsParts.Style("Ag1Button"), Content = "Save key", IsEnabled = enabled };
        AutomationProperties.SetAutomationId(keep, id + ".save");
        keep.Click += (_, _) => Faults.Run(async () =>
        {
            string key = box.Password;
            box.Password = string.Empty;
            _ = await save(key).ConfigureAwait(true);
        });
        var forget = new Button { Style = SettingsParts.Style("Ag1Button"), Content = "Remove", IsEnabled = enabled, Visibility = kept ? Visibility.Visible : Visibility.Collapsed };
        AutomationProperties.SetAutomationId(forget, id + ".remove");
        forget.Click += (_, _) => Faults.Run(() => remove());
        box.IsEnabled = enabled;
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        controls.Children.Add(box);
        controls.Children.Add(keep);
        controls.Children.Add(forget);
        Body.Children.Add(SettingsParts.Frame([BehaviourParts.FormRow("Your key", line, controls)]));
        return forget;
    }

    private ComboBox Choice(string id, string name, IReadOnlyList<(string Value, string Name)> choices, bool enabled, double width, Func<string, Task<bool>> choose)
    {
        var box = new ComboBox
        {
            Style = SettingsParts.Style("Ag1SettingsComboBox"),
            ItemsSource = choices.Select(static choice => choice.Name).ToList(),
            Width = width,
            HorizontalAlignment = HorizontalAlignment.Right,
            IsEnabled = enabled,
            Tag = choices,
        };
        AutomationProperties.SetAutomationId(box, id);
        AutomationProperties.SetName(box, name);
        box.SelectionChanged += (_, _) =>
        {
            if (!_showing && box.SelectedIndex >= 0 && box.Tag is IReadOnlyList<(string Value, string Name)> listed && box.SelectedIndex < listed.Count)
            {
                Faults.Run(async () =>
                {
                    _ = await choose(listed[box.SelectedIndex].Value).ConfigureAwait(true);
                    if (Model is { } model)
                    {
                        Select(model);
                    }
                });
            }
        };
        return box;
    }

    private void Select(WebSearchViewModel model)
    {
        _showing = true;
        Pick(_provider, WebSearchViewModel.Providers, model.Provider);
        if (_region is { } region)
        {
            region.Tag = model.Regions;
            Pick(region, model.Regions, model.Region);
        }

        Pick(_icons, WebSearchViewModel.IconSources, model.Icons);
        _showing = false;
    }

    private static void Pick(ComboBox? box, IReadOnlyList<(string Value, string Name)> choices, string value)
    {
        if (box is not null)
        {
            box.SelectedIndex = choices.ToList().FindIndex(choice => string.Equals(choice.Value, value, StringComparison.Ordinal));
        }
    }
}
