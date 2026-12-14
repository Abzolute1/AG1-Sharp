using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Settings → Skills (skills of 2026-12-10): one thin frame of every skill the Host knows, each a row of its name, what it does, and a
/// quiet line of where it comes from and why it is not given to a model when it is not, with its switch at the right. A switch saves at
/// once; a skill that cannot be turned on has none. Under the frame, one line on how to add a skill. Nothing else is on the page.
/// </summary>
internal sealed class SkillsView : HostTopicView<SkillsViewModel>
{
    /// <summary>The data of the page's icon: an open book.</summary>
    public const string Icon = "M8,4.2 C6.6,3.2 4.6,2.8 2.5,3 V12.5 C4.6,12.3 6.6,12.7 8,13.7 C9.4,12.7 11.4,12.3 13.5,12.5 V3 C11.4,2.8 9.4,3.2 8,4.2 Z M8,4.2 V13.7";

    public SkillsView()
        : base("Skills are instructions, with files, that a model reads when a task needs them. A skill that is on is listed for the model, and you can start one yourself by typing / and its name.", "skills")
    {
    }

    /// <inheritdoc />
    protected override string LoadingWords => "Reading your skills…";

    /// <inheritdoc />
    protected override SkillsViewModel Make(ISettingsCalls calls, IUiDispatcher ui) => new(calls, ui);

    /// <inheritdoc />
    protected override void Watch(SkillsViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Skills.CollectionChanged += (_, _) => Later();
    }

    /// <inheritdoc />
    protected override void Fill(SkillsViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        Body.Children.Add(SettingsParts.Heading("Your skills", first: true));
        if (model.IsEmpty || model.Skills.Count == 0)
        {
            Body.Children.Add(SettingsStates.Empty("No skill yet", SkillsViewModel.AddLine, "skills.empty", Icon));
            return;
        }

        Border frame = SettingsParts.Frame(model.Skills.Select(row => (UIElement)Row(model, row)));
        AutomationProperties.SetAutomationId(frame, "skills.list");
        AutomationProperties.SetName(frame, "Your skills");
        Body.Children.Add(frame);
        Body.Children.Add(BehaviourParts.Help(SkillsViewModel.AddLine));
    }

    private static Grid Row(SkillsViewModel model, SkillRow row)
    {
        var line = new TextBlock();
        var words = new StackPanel { Spacing = 2 };
        words.Children.Add(new TextBlock { Text = row.Description, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock { Text = row.Line, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap });
        ToggleSwitch? toggle = null;
        if (row.CanSwitch)
        {
            toggle = new ToggleSwitch { Style = SettingsParts.Style("Ag1Switch"), OnContent = string.Empty, OffContent = string.Empty, IsOn = row.IsOn, IsEnabled = model.CanChange };
            AutomationProperties.SetAutomationId(toggle, "skills.switch." + row.Source + "." + row.Name);
            AutomationProperties.SetName(toggle, "Give a model the skill " + row.Name);
            toggle.Toggled += (_, _) => Faults.Run(async () => await model.SwitchAsync(row, toggle.IsOn, CancellationToken.None).ConfigureAwait(true));
        }

        Grid setting = SettingsParts.Setting(row.Name, line, toggle);
        line.Visibility = Visibility.Collapsed;
        ((StackPanel)setting.Children[0]).Children.Add(words);
        AutomationProperties.SetAutomationId(setting, "skills.row." + row.Source + "." + row.Name);
        AutomationProperties.SetName(setting, row.Name + ": " + row.Description + ". " + row.Line);
        return setting;
    }
}
