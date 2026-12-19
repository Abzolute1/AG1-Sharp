using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Settings → Models, fleshed out like Cursor's (2026-12-03): a search over every model a session can use, then one group per provider in
/// the Host's order. A group's first row is its provider's key, said in words, replaced or removed in place; then each model with its
/// muted line and the switch "show in the model menu". The model on this PC is listed with the rest, as the Host names it: the one the
/// local server starts with, chosen in Models → Local models (D-P8-97, 2026-12-04; before, each library model had a switch here and the
/// first switched on won). The model menu lists exactly the models switched on (and the one in use). A switch shows what the Host answered.
/// </summary>
internal sealed class ModelMenuView : HostTopicView<ModelMenuViewModel>
{
    private readonly StackPanel _groups = new();
    private TextBox? _search;

    private readonly ProvidersView _directory;
    private readonly List<Action> _closeEditors = [];
    private readonly Dictionary<string, FrameworkElement> _keyRows = new(StringComparer.Ordinal);
    private string? _reveal;

    public ModelMenuView(ProvidersView directory)
        : base("Choose which models appear in the chat menu and which one starts a new chat.", "models.menu")
    {
        _directory = directory;
        directory.KeyAdded += (_, args) =>
        {
            _reveal = args.ProviderId;
            if (_search is { } search)
            {
                search.Text = string.Empty;
            }

            RevealKey();
        };
        // The model list and the provider list arrive independently. The second
        // response must complete the page even when a key was saved before startup.
        directory.KeysRead += (_, _) =>
        {
            if (Model is { IsLoading: false, IsFailed: false } ready)
            {
                Groups(ready);
            }
        };
    }

    /// <inheritdoc />
    protected override string LoadingWords => "Reading your models…";

    /// <inheritdoc />
    protected override ModelMenuViewModel Make(ISettingsCalls calls, IUiDispatcher ui) => new(calls, ui);

    /// <inheritdoc />
    protected override void Fill(ModelMenuViewModel model)
    {
        Border search = SettingsControls.Search("Search models", words => model.Query = words, "models.search", out TextBox box);
        box.Text = model.Query;
        _search = box;
        search.Margin = new Thickness(0, 24, 0, 0);
        Body.Children.Add(search);
        Body.Children.Add(_groups);
        Groups(model);
    }

    /// <inheritdoc />
    protected override void OnChanged(ModelMenuViewModel model, string? property)
    {
        // Typing in the search refills the groups only: the field keeps the keyboard.
        if (property is nameof(ModelMenuViewModel.Groups) or nameof(ModelMenuViewModel.Query))
        {
            Groups(model);
        }
    }

    /// <inheritdoc />
    public override void Left()
    {
        _reveal = null;
        base.Left();
        CloseEditors();
        if (_search is { } search)
        {
            search.Text = string.Empty;
        }
    }

    private void CloseEditors()
    {
        foreach (Action close in _closeEditors)
        {
            close();
        }
    }

    private void Groups(ModelMenuViewModel model)
    {
        CloseEditors();
        _closeEditors.Clear();
        _keyRows.Clear();
        _groups.Children.Clear();
        IReadOnlyList<(string ProviderId, string Provider, IReadOnlyList<ModelMenuRow> Rows)> groups = model.Groups;
        foreach ((string providerId, string provider, IReadOnlyList<ModelMenuRow> rows) in groups)
        {
            var parts = new List<UIElement>();
            if (Key(providerId) is { } key)
            {
                parts.Add(key);
            }

            parts.AddRange(rows.Select(row => (UIElement)Row(model, row)));

            _groups.Children.Add(SettingsParts.Group(provider, [.. parts]));
        }

        // A connected service can temporarily offer no models. Keep its credential
        // manageable without requiring it to return a usable model first.
        if (string.IsNullOrWhiteSpace(model.Query) && _directory.DirectoryModel is { } directory)
        {
            foreach (ProviderRow row in directory.ConnectedRows)
            {
                if (!groups.Any(group => string.Equals(group.ProviderId, row.Id, StringComparison.Ordinal)) && Key(row.Id) is { } key)
                {
                    _groups.Children.Add(SettingsParts.Group(row.Name, key));
                }
            }
        }

        if (groups.Count == 0 && !string.IsNullOrWhiteSpace(model.Query))
        {
            var none = new TextBlock
            {
                Text = "No models match your search.",
                Style = SettingsParts.Style("Ag1SettingsLine"),
                TextWrapping = TextWrapping.Wrap,
            };
            AutomationProperties.SetLiveSetting(none, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            _groups.Children.Add(SettingsParts.Group(string.Empty, new Border { Padding = new Thickness(16, 12, 16, 12), Child = none }));
        }

        RevealKey();
    }

    // Both lists can refresh after Save. Resolve the current element at layout time,
    // and never steal focus or reopen a password field on a page the owner has left.
    private void RevealKey()
    {
        if (_reveal is null)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_reveal is { } id && IsLoaded && _keyRows.TryGetValue(id, out FrameworkElement? row) && row.IsLoaded)
            {
                _reveal = null;
                row.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.2, AnimationDesired = false });
            }
        });
    }

    /// <summary>A model and its switch; the switch shows what the Host holds after each change.</summary>
    private static Grid Row(ModelMenuViewModel model, ModelMenuRow row)
    {
        ToggleSwitch toggle = SettingsControls.Switch(row.Shown || row.InUse, row.AutomationId, "Show " + row.Name + " in the model menu", _ => { });
        toggle.IsEnabled = model.CanChange && !row.InUse;
        toggle.Toggled += (_, _) =>
        {
            if (toggle.IsOn == row.Shown)
            {
                return;
            }

            Faults.Run(async () =>
            {
                if (!await model.ShowInMenuAsync(row, toggle.IsOn, CancellationToken.None).ConfigureAwait(true))
                {
                    toggle.IsOn = row.Shown;
                }
            });
        };
        return SettingsParts.Setting(row.Name, row.InUse ? row.Line + " · always in the menu while in use" : row.Line, toggle);
    }

    /// <summary>
    /// The provider's key at its group's head: its state in words, Replace key and Remove; Replace opens the key's field in place. The key's
    /// box is read once when Save or Enter sends it and emptied at once; it is never bound, named, logged or copied.
    /// </summary>
    private StackPanel? Key(string providerId)
    {
        if (_directory.DirectoryModel is not { } providers || providers.ConnectedRows.FirstOrDefault(row => string.Equals(row.Id, providerId, StringComparison.Ordinal)) is not { } provider || provider.Info.NeedsAddress)
        {
            return null;
        }

        var field = new PasswordBox { Style = SettingsParts.Style("Ag1SettingsField"), PlaceholderText = "Paste the new key" };
        var save = new Button { Style = SettingsParts.Style("Ag1SettingsPrimary"), Content = "Save key" };
        var cancel = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Cancel" };
        var replace = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Replace key", IsEnabled = provider.CanReplace };
        var remove = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Remove", IsEnabled = provider.CanRemove };
        Named(field, provider.AutomationId + ".group.value", "New API key for " + provider.Name);
        Named(replace, provider.AutomationId + ".group.replace", "Replace the key of " + provider.Name);
        Named(remove, provider.AutomationId + ".group.remove", "Remove the key of " + provider.Name + "; its models leave the menu");
        Named(cancel, provider.AutomationId + ".group.cancel", "Cancel replacing the key of " + provider.Name);
        Named(save, provider.AutomationId + ".group.save", "Save the new key of " + provider.Name);
        var note = new TextBlock { Text = provider.Note, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Visibility = provider.HasNote ? Visibility.Visible : Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(replace);
        buttons.Children.Add(remove);
        var head = SettingsParts.Setting("API key", provider.State.Length > 0 ? provider.State + ", kept in Windows' credential vault" : "No key", buttons);
        Grid line = Editor(field, save, cancel);
        var block = new StackPanel();
        block.Children.Add(head);
        block.Children.Add(line);
        note.Margin = new Thickness(16, 0, 16, 12);
        block.Children.Add(note);

        void Close()
        {
            field.Password = string.Empty;
            line.Visibility = Visibility.Collapsed;
            replace.IsEnabled = provider.CanReplace;
        }

        void Send()
        {
            if (provider.IsBusy)
            {
                return;
            }

            string key = field.Password;
            field.Password = string.Empty;
            Faults.Run(async () =>
            {
                bool kept = await providers.SaveAsync(provider, key, CancellationToken.None).ConfigureAwait(true);
                note.Text = provider.Note;
                note.Visibility = provider.HasNote ? Visibility.Visible : Visibility.Collapsed;
                if (kept)
                {
                    Close();
                }
            });
        }

        _closeEditors.Add(Close);
        replace.Click += (_, _) =>
        {
            line.Visibility = Visibility.Visible;
            replace.IsEnabled = false;
            field.Focus(FocusState.Programmatic);
        };
        cancel.Click += (_, _) => Close();
        save.Click += (_, _) => Send();
        SendOnEnter(field, Send);
        remove.Click += (_, _) => Faults.Run(async () =>
        {
            await providers.RemoveAsync(provider, CancellationToken.None).ConfigureAwait(true);
            _directory.ShowRemoved(provider);
        });
        _keyRows[providerId] = block;
        Named(block, provider.AutomationId + ".group", provider.AccessibleName);
        AutomationProperties.SetAccessibilityView(block, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Content);
        return block;
    }

    private static Grid Editor(PasswordBox field, Button save, Button cancel)
    {
        // The field narrows with the column, up to the shared field width, so a small window never pushes its buttons out.
        var line = new Grid { ColumnSpacing = 8, Margin = new Thickness(16, 0, 16, 12), Visibility = Visibility.Collapsed };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = SettingsParts.FieldWidth });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(save, 1);
        Grid.SetColumn(cancel, 2);
        line.Children.Add(field);
        line.Children.Add(save);
        line.Children.Add(cancel);
        return line;
    }

    private static void SendOnEnter(PasswordBox field, Action send)
    {
        field.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter)
            {
                args.Handled = true;
                send();
            }
        };
    }

    private static void Named(FrameworkElement element, string automationId, string name)
    {
        AutomationProperties.SetAutomationId(element, automationId);
        AutomationProperties.SetName(element, name);
    }
}
