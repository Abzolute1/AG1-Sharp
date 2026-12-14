using System.Globalization;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Models → Agents: "Agents at the same time" for new sessions, a choice of 1 to 16 saved at once; then Ultra in one line where a model
/// offers it, or plainly that none does.
/// </summary>
internal sealed class AgentsView : HostTopicView<AgentsViewModel>
{
    private bool _showing;
    private ComboBox? _limit;

    public AgentsView()
        : base("Agents work side by side on the parts of a larger task. This is what new sessions start with.", "agents")
    {
    }

    /// <inheritdoc />
    protected override string LoadingWords => "Reading the agents settings…";

    /// <inheritdoc />
    protected override AgentsViewModel Make(ISettingsCalls calls, IUiDispatcher ui) => new(calls, ui);

    /// <inheritdoc />
    protected override void Fill(AgentsViewModel model)
    {
        Body.Children.Add(SettingsParts.Heading("New sessions", first: true));
        var limit = new ComboBox
        {
            Style = SettingsParts.Style("Ag1SettingsComboBox"),
            ItemsSource = AgentsViewModel.Limits.Select(static count => count.ToString(CultureInfo.InvariantCulture)).ToList(),
            Width = 88,
            HorizontalAlignment = HorizontalAlignment.Right,
            IsEnabled = model.CanChange,
        };
        Typography.SetNumeralAlignment(limit, FontNumeralAlignment.Tabular);
        AutomationProperties.SetAutomationId(limit, "agents.limit");
        AutomationProperties.SetName(limit, "Agents at the same time in a new session: " + model.LimitWords);
        Select(limit, model);
        _limit = limit;
        limit.SelectionChanged += (_, _) =>
        {
            if (!_showing && limit.SelectedIndex >= 0)
            {
                Faults.Run(async () =>
                {
                    _ = await model.SetAgentsAsync(AgentsViewModel.Limits[limit.SelectedIndex], CancellationToken.None).ConfigureAwait(true);
                    Select(limit, model);
                });
            }
        };
        var line = new TextBlock { Text = "How many may work at once. More finishes large tasks sooner and uses more of your model at the same time. A model on this PC or your own network works with one." };
        Body.Children.Add(SettingsParts.Frame([BehaviourParts.FormRow("Agents at the same time", line, limit)]));

        Body.Children.Add(SettingsParts.Heading("Ultra"));
        var ultra = new StackPanel { Padding = new Thickness(16, 12, 16, 12), Tag = SettingsParts.SettingMark + "Ultra" };
        if (model.HasUltra)
        {
            var words = new TextBlock { Text = AgentsViewModel.UltraLine, Style = SettingsParts.Style("Ag1SettingsName"), TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetAutomationId(words, "agents.ultra");
            ultra.Children.Add(words);
        }

        var offered = new TextBlock { Text = model.UltraWords, Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(offered, "agents.ultra.models");
        AutomationProperties.SetName(offered, model.UltraWords);
        ultra.Children.Add(offered);
        Body.Children.Add(SettingsParts.Frame([ultra]));
    }

    /// <inheritdoc />
    protected override void OnChanged(AgentsViewModel model, string? property)
    {
        if (property is nameof(AgentsViewModel.Agents) && _limit is { } limit)
        {
            // Only the choice follows: the page is not rebuilt under the keyboard.
            Select(limit, model);
            AutomationProperties.SetName(limit, "Agents at the same time in a new session: " + model.LimitWords);
        }
        else if (property is nameof(AgentsViewModel.UltraModels) or nameof(AgentsViewModel.UltraLater))
        {
            Later();
        }
    }

    private void Select(ComboBox limit, AgentsViewModel model)
    {
        _showing = true;
        limit.SelectedIndex = AgentsViewModel.Limits.ToList().IndexOf(model.Agents);
        _showing = false;
    }
}
