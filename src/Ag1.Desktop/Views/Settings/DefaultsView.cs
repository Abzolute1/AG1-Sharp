using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Models → Defaults: the model new sessions start with, one choice row per model a session can use in one thin frame (its provider,
/// where it runs, its reasoning levels), saved at once; then, as plain form rows, the reasoning level new sessions of each model start
/// at, Ultra for new sessions where a model offers it (2026-12-03), and the offer to plan a large goal first (2026-12-11), each saved at
/// once and following the Host's changes in place.
/// </summary>
internal sealed class DefaultsView : HostTopicView<DefaultsViewModel>
{
    private readonly List<(DefaultModelRow Row, ComboBox Choice, TextBlock Line)> _levels = [];
    private ToggleSwitch? _ultra;
    private ToggleSwitch? _planOffer;
    private bool _showing;

    private readonly Action _openLocalModels;

    public DefaultsView(Action openLocalModels)
        : base("The model a new session starts with. Sessions already open keep theirs.", "defaults")
    {
        _openLocalModels = openLocalModels;
    }

    /// <inheritdoc />
    protected override string LoadingWords => "Reading your models…";

    /// <inheritdoc />
    protected override DefaultsViewModel Make(ISettingsCalls calls, IUiDispatcher ui) => new(calls, ui);

    /// <inheritdoc />
    protected override string? LockedWords(DefaultsViewModel model) => model.Locked;

    /// <inheritdoc />
    protected override void Fill(DefaultsViewModel model)
    {
        if (model.StoreProblem.Length > 0)
        {
            Body.Children.Add(BehaviourParts.Help(model.StoreProblem));
        }

        if (model.IsEmpty)
        {
            var local = new Button { Content = "Local models", Style = SettingsParts.Style("Ag1SettingsButton") };
            AutomationProperties.SetAutomationId(local, "models.defaults.local");
            AutomationProperties.SetName(local, "Open Local models");
            local.Click += (_, _) => _openLocalModels();
            var details = new TextBlock { Text = DefaultsViewModel.NoneYetText };
            AutomationProperties.SetAutomationId(details, "models.none");
            AutomationProperties.SetName(details, details.Text);
            Body.Children.Add(SettingsParts.Group("Get started", SettingsParts.Setting("Connect a model", details, local)));
            return;
        }

        Body.Children.Add(SettingsParts.Heading("Model for new sessions", first: true));
        if (model.HasNone)
        {
            var none = new TextBlock { Text = DefaultsViewModel.NoneText, Style = SettingsParts.Style("Ag1TextInterface"), Margin = new Thickness(8, 0, 8, 12), TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetAutomationId(none, "models.none");
            AutomationProperties.SetName(none, none.Text);
            Body.Children.Add(none);
        }

        var choices = new List<RadioButton>();
        foreach (DefaultModelRow row in model.Models)
        {
            RadioButton choice = BehaviourParts.ChoiceRow(row.Name, row.Line, "models.default", row.AutomationId, row.AccessibleName);
            choice.IsChecked = row.IsChosen;
            choice.IsEnabled = model.CanChoose;
            choice.Checked += (_, _) =>
            {
                if (!_showing)
                {
                    Faults.Run(async () =>
                    {
                        _ = await model.ChooseAsync(row, CancellationToken.None).ConfigureAwait(true);
                        Recheck(choices, model);
                    });
                }
            };
            choices.Add(choice);
        }

        Border frame = SettingsParts.Frame(choices);
        AutomationProperties.SetAutomationId(frame, "models.default");
        AutomationProperties.SetName(frame, "The model new sessions start with");
        Body.Children.Add(frame);
        Body.Children.Add(BehaviourParts.Help("Use Add provider above to connect another service, or Custom server to enter an address."));

        _levels.Clear();
        _ultra = null;
        _planOffer = null;
        if (model.HasNewSessionSettings && model.Leveled.Count > 0)
        {
            Body.Children.Add(SettingsParts.Heading("Reasoning"));
            Body.Children.Add(SettingsParts.Frame([.. model.Leveled.Select(row => (UIElement)Level(model, row))]));

            Body.Children.Add(BehaviourParts.Help("A session's own level is chosen in the model menu under the message box."));
        }

        if (model.HasUltra)
        {
            Body.Children.Add(SettingsParts.Heading("Ultra"));
            Body.Children.Add(SettingsParts.Frame([Ultra(model)]));
        }

        if (model.HasNewSessionSettings)
        {
            Body.Children.Add(SettingsParts.Heading("Plan first"));
            Body.Children.Add(SettingsParts.Frame([PlanOffer(model)]));
        }
    }

    /// <summary>The offer to plan a large goal first (2026-12-11): one switch, saved at once, for the next goal started.</summary>
    private Grid PlanOffer(DefaultsViewModel model)
    {
        var toggle = new ToggleSwitch { Style = SettingsParts.Style("Ag1Switch"), OnContent = string.Empty, OffContent = string.Empty, IsOn = model.PlanOffer, IsEnabled = model.CanChange };
        AutomationProperties.SetAutomationId(toggle, "models.plan-offer");
        AutomationProperties.SetName(toggle, "Offer to plan a large goal first");
        toggle.Toggled += (_, _) =>
        {
            if (!_showing)
            {
                Faults.Run(async () =>
                {
                    _ = await model.SetPlanOfferAsync(toggle.IsOn, CancellationToken.None).ConfigureAwait(true);
                    Follow(model);
                });
            }
        };
        _planOffer = toggle;
        return BehaviourParts.FormRow("Offer to plan a large goal first", new TextBlock { Text = DefaultsViewModel.PlanOfferLine }, toggle);
    }

    /// <summary>Ultra for new sessions: one switch, saved at once, with the models it applies to under its name.</summary>
    private Grid Ultra(DefaultsViewModel model)
    {
        var toggle = new ToggleSwitch { Style = SettingsParts.Style("Ag1Switch"), OnContent = string.Empty, OffContent = string.Empty, IsOn = model.DefaultUltra, IsEnabled = model.CanChange };
        AutomationProperties.SetAutomationId(toggle, "models.default-ultra");
        AutomationProperties.SetName(toggle, "Ultra for new sessions");
        toggle.Toggled += (_, _) =>
        {
            if (!_showing)
            {
                Faults.Run(async () =>
                {
                    _ = await model.SetUltraAsync(toggle.IsOn, CancellationToken.None).ConfigureAwait(true);
                    Follow(model);
                });
            }
        };
        _ultra = toggle;
        return BehaviourParts.FormRow("Ultra for new sessions", new TextBlock { Text = model.UltraLine }, toggle);
    }

    /// <summary>One model's level for new sessions: its name, the level in words, and the choice of its levels at the right.</summary>
    private Grid Level(DefaultsViewModel model, DefaultModelRow row)
    {
        var choice = new ComboBox { Style = SettingsParts.Style("Ag1SettingsComboBox"), ItemsSource = row.LevelChoices, SelectedIndex = row.LevelIndex, Width = SettingsParts.ChoiceWidth, IsEnabled = model.CanChange };
        AutomationProperties.SetAutomationId(choice, row.LevelId);
        AutomationProperties.SetName(choice, "Level new sessions of " + row.Name + " start at");
        choice.SelectionChanged += (_, _) =>
        {
            if (!_showing && choice.SelectedIndex >= 0)
            {
                Faults.Run(async () =>
                {
                    _ = await model.SetLevelAsync(row, choice.SelectedIndex, CancellationToken.None).ConfigureAwait(true);
                    Follow(model);
                });
            }
        };
        var line = new TextBlock { Text = row.LevelLine };
        _levels.Add((row, choice, line));
        return BehaviourParts.FormRow(row.Name, line, choice);
    }

    /// <summary>Sets each choice to what the Host holds now, without rebuilding the page under the keyboard.</summary>
    private void Follow(DefaultsViewModel model)
    {
        _showing = true;
        foreach ((DefaultModelRow row, ComboBox choice, TextBlock line) in _levels)
        {
            choice.SelectedIndex = row.LevelIndex;
            line.Text = row.LevelLine;
        }

        if (_ultra is { } ultra)
        {
            ultra.IsOn = model.DefaultUltra;
        }

        if (_planOffer is { } planOffer)
        {
            planOffer.IsOn = model.PlanOffer;
        }

        _showing = false;
    }

    /// <inheritdoc />
    protected override void Watch(DefaultsViewModel model) => model.Models.CollectionChanged += (_, _) => Later();

    /// <inheritdoc />
    protected override void OnChanged(DefaultsViewModel model, string? property)
    {
        // The rows are made anew with each answer: what is checked is always the Host's. What new sessions start with follows in place.
        if (property is nameof(DefaultsViewModel.Reasoning) or nameof(DefaultsViewModel.HasNone) or nameof(DefaultsViewModel.IsFixed) or nameof(DefaultsViewModel.StoreProblem) or nameof(DefaultsViewModel.HasNewSessionSettings))
        {
            Show();
        }
        else if (property is nameof(DefaultsViewModel.DefaultUltra) or nameof(DefaultsViewModel.PlanOffer) or nameof(DefaultsViewModel.Leveled))
        {
            Follow(model);
        }
    }

    private void Recheck(List<RadioButton> choices, DefaultsViewModel model)
    {
        _showing = true;
        for (int index = 0; index < choices.Count && index < model.Models.Count; index++)
        {
            choices[index].IsChecked = model.Models[index].IsChosen;
        }

        _showing = false;
    }
}
