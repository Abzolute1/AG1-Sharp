using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Access: the level the model works at, one choice row per level the Host offers with its one line, asked of the Host and confirmed in
/// the approval sheet; Full access confirmed in place first, in plain words, with no floating card; the owner's approval cards, small or
/// full (2026-12-13), in the same choice rows; the folders and toolchains the model
/// may use, read only, with the way to Folders and tools. (Whether this window is left out of screenshots is Appearance's since 2026-12-03.)
/// </summary>
internal sealed class AccessView : HostTopicView<AccessViewModel>
{
    private bool _showing;

    public AccessView()
        : base("How freely the model works on this PC. Each change of level is confirmed in the approval sheet, and everything the model does is recorded.", "access")
    {
    }

    /// <inheritdoc />
    protected override string LoadingWords => "Reading the level and the folders…";

    /// <inheritdoc />
    protected override AccessViewModel Make(ISettingsCalls calls, IUiDispatcher ui) => new(calls, ui);

    /// <inheritdoc />
    protected override void Watch(AccessViewModel model)
    {
        model.Folders.CollectionChanged += (_, _) => Later();
        model.Toolchains.CollectionChanged += (_, _) => Later();
    }

    /// <inheritdoc />
    public override void Left()
    {
        base.Left();
        Model?.Cancel();
    }

    /// <inheritdoc />
    protected override void Fill(AccessViewModel model)
    {
        Body.Children.Add(SettingsParts.Heading("Level", first: true));
        Body.Children.Add(SettingsParts.Block(Levels(model), inset: false));
        if (model.Confirming is { } confirming)
        {
            Body.Children.Add(Confirmation(model, confirming));
        }

        if (model.HasCards)
        {
            Body.Children.Add(SettingsParts.Heading("Approval cards"));
            Body.Children.Add(SettingsParts.Block(Cards(model), inset: false));
        }

        if (model.FoldersProblem.Length > 0)
        {
            Body.Children.Add(SettingsParts.Heading("Folders and toolchains"));
            Body.Children.Add(new TextBlock { Text = model.FoldersProblem, Style = SettingsParts.Style("Ag1TextInterface"), Margin = new Thickness(8, 0, 8, 0), TextWrapping = TextWrapping.Wrap });
        }
        else
        {
            Body.Children.Add(List("Folders the model may work in", model.Folders, "No folder yet", "access.folders"));
            Body.Children.Add(List("Toolchains it may run", model.Toolchains, "No toolchain yet", "access.toolchains"));
        }

        Body.Children.Add(BehaviourParts.Help("They are granted and removed in Folders and tools."));
        Body.Children.Add(BehaviourParts.Link("Change in Folders and tools", "access.folders.change", () => Context?.Nav.Show("workspaces")));
    }

    /// <inheritdoc />
    protected override void OnChanged(AccessViewModel model, string? property)
    {
        if (property is nameof(AccessViewModel.Mode) or nameof(AccessViewModel.Confirming) or nameof(AccessViewModel.IsBusy) or nameof(AccessViewModel.FoldersProblem) or nameof(AccessViewModel.SmallCards) or nameof(AccessViewModel.HasCards))
        {
            Later();
        }
    }

    private RadioButtons Levels(AccessViewModel model)
    {
        var choices = new RadioButtons { HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = model.CanChoose };
        foreach (AccessLevel level in model.Levels)
        {
            bool standard = AccessViewModel.IsDefault(level);
            RadioButton choice = BehaviourParts.ChoiceRow(level.Label, level.Description, "access.level", "settings.mode." + level.Key, level.Label + (standard ? ", the default" : string.Empty) + ": " + level.Description, standard ? "Default" : string.Empty);
            choice.Tag = level.Key;
            choices.Items.Add(choice);
        }

        SettingsBinds.Fill(choices);
        AutomationProperties.SetAutomationId(choices, "settings.mode");
        AutomationProperties.SetName(choices, "The level the model works at; a change is confirmed in the approval sheet");
        _showing = true;
        choices.SelectedIndex = model.Levels.ToList().FindIndex(level => string.Equals(level.Key, model.Confirming?.Key ?? model.Mode, StringComparison.Ordinal));
        _showing = false;
        choices.SelectionChanged += (_, _) =>
        {
            if (!_showing && choices.SelectedItem is RadioButton { Tag: string key })
            {
                Faults.Run(() => model.ChooseAsync(key, CancellationToken.None));
            }
        };
        return choices;
    }

    /// <summary>Small, the default, or Full: how an approval card opens, and what must be on it before the owner can approve.</summary>
    private RadioButtons Cards(AccessViewModel model)
    {
        var choices = new RadioButtons { HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = model.CanChange };
        const string SmallLine = "One line, details a click away";
        const string FullLine = "Everything on the card before you can approve";
        RadioButton small = BehaviourParts.ChoiceRow("Small", SmallLine, "access.cards", "settings.approval-cards.small", "Small, the default: " + SmallLine, "Default");
        RadioButton full = BehaviourParts.ChoiceRow("Full", FullLine, "access.cards", "settings.approval-cards.full", "Full: " + FullLine);
        choices.Items.Add(small);
        choices.Items.Add(full);
        SettingsBinds.Fill(choices);
        AutomationProperties.SetAutomationId(choices, "settings.approval-cards");
        AutomationProperties.SetName(choices, "Approval cards: how a question for your approval opens");
        _showing = true;
        choices.SelectedIndex = model.SmallCards ? 0 : 1;
        _showing = false;
        choices.SelectionChanged += (_, _) =>
        {
            if (!_showing && choices.SelectedIndex is 0 or 1)
            {
                Faults.Run(() => model.ChooseCardsAsync(choices.SelectedIndex == 0, CancellationToken.None));
            }
        };
        return choices;
    }

    /// <summary>The confirmation of Full access, in place under the levels on the fill of a row opened in place: what it means, then "Use full access" and "Keep the current level".</summary>
    private static StackPanel Confirmation(AccessViewModel model, AccessLevel level)
    {
        var block = new StackPanel { Spacing = 12, Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(16, 16, 16, 16), Background = SettingsParts.Brush("Ag1PanelBrush"), CornerRadius = new CornerRadius(10) };
        block.Children.Add(new TextBlock { Text = "Use full access?", Style = SettingsParts.Style("Ag1SettingsName") });
        var words = new TextBlock { Text = AccessViewModel.FullAccessWarning, Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(words, "access.full.words");
        block.Children.Add(words);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var use = new Button { Style = SettingsParts.Style("Ag1SettingsPrimary"), Content = "Use full access" };
        var keep = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Keep the current level" };
        AutomationProperties.SetAutomationId(use, "access.full.confirm");
        AutomationProperties.SetAutomationId(keep, "access.full.cancel");
        use.Click += (_, _) => Faults.Run(() => model.ConfirmAsync(CancellationToken.None));
        keep.Click += (_, _) => model.Cancel();
        actions.Children.Add(use);
        actions.Children.Add(keep);
        block.Children.Add(actions);
        AutomationProperties.SetAutomationId(block, "access.full");
        AutomationProperties.SetName(block, "Use " + level.Label + "? " + AccessViewModel.FullAccessWarning);
        keep.Loaded += (_, _) => keep.Focus(FocusState.Programmatic);
        return block;
    }

    private static StackPanel List(string label, System.Collections.ObjectModel.ObservableCollection<string> items, string none, string automationId)
    {
        var part = new StackPanel();
        part.Children.Add(SettingsParts.Heading(label));
        if (items.Count == 0)
        {
            var empty = new TextBlock { Text = none, Style = SettingsParts.Style("Ag1SettingsLine") };
            AutomationProperties.SetAutomationId(empty, automationId + ".none");
            part.Children.Add(SettingsParts.Frame([new Border { Padding = new Thickness(16, 12, 16, 12), Child = empty }]));
            return part;
        }

        Border frame = SettingsParts.Frame(items.Select(static item => (UIElement)SettingsParts.Row(item, null, item)));
        AutomationProperties.SetAutomationId(frame, automationId);
        AutomationProperties.SetName(frame, label);
        part.Children.Add(frame);
        return part;
    }
}
