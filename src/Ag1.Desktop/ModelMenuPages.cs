using Ag1.Desktop.Menus;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>Rows and nested pages use the model list and session that were visible when the menu was built.</summary>
internal sealed class ModelMenuPages(MenuSheet sheet, ModelChoices choices, Action<string, string?> choose, Action<bool> ultra)
{
    /// <summary>The effort popover, in place of the menu: the level's name over the model's, the slider, and its two ends in words.</summary>
    public StackPanel EffortPage(bool canChoose)
    {
        ReasoningLevels reasoning = choices.Reasoning;
        string model = choices.Label;
        var slider = new EffortSlider([.. reasoning.Levels.Select(static level => level.Label)], choices.EffortIndex) { IsEnabled = canChoose };
        AutomationProperties.SetAutomationId(slider, "composer.model.effort.slider");
        AutomationProperties.SetName(slider, "Effort for " + model);
        TextBlock level = MenuRow.Text(slider.ValueText, "Ag1TextUiMedium", "Ag1ForegroundBrush");
        level.FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["Ag1InterfaceFontSemiBold"];
        level.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        level.HorizontalAlignment = HorizontalAlignment.Center;
        AutomationProperties.SetAutomationId(level, "composer.model.effort.level");
        AutomationProperties.SetLiveSetting(level, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        TextBlock name = MenuRow.Text(model, "Ag1TextCaption", "Ag1SubtleForegroundBrush");
        name.HorizontalAlignment = HorizontalAlignment.Center;
        var heading = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        heading.Children.Add(level);
        heading.Children.Add(name);
        var ends = new Grid();
        ends.Children.Add(MenuRow.Text("Faster", "Ag1TextCaption", "Ag1SubtleForegroundBrush"));
        TextBlock longer = MenuRow.Text("Thinks longer", "Ag1TextCaption", "Ag1SubtleForegroundBrush");
        longer.HorizontalAlignment = HorizontalAlignment.Right;
        ends.Children.Add(longer);
        var page = new StackPanel { Spacing = 12, Padding = new Thickness(12, 8, 12, 4), Tag = slider };
        AutomationProperties.SetName(page, "Effort");
        page.Children.Add(heading);
        page.Children.Add(slider);
        page.Children.Add(ends);
        slider.Moved += _ => level.Text = slider.ValueText;
        slider.Committed += index =>
        {
            string key = reasoning.Levels[index].Key;
            if (choices.InUse is { } profile)
            {
                choose(profile, key);
            }
        };
        slider.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Back)
            {
                sheet.Pop();
                args.Handled = true;
            }
        };
        return page;
    }

    /// <summary>The page of the models not listed at the top, grouped by provider, with a row back.</summary>
    public StackPanel MorePage(IReadOnlyList<(string Provider, IReadOnlyList<ModelChoice> Models)> more, bool canChoose)
    {
        var page = new StackPanel();
        MenuRow back = MenuRow.Back("More models", "composer.model.more.back");
        back.Run = sheet.Pop;
        page.Children.Add(back);
        foreach ((string provider, IReadOnlyList<ModelChoice> models) in more)
        {
            page.Children.Add(MenuRow.Heading(provider));
            foreach (ModelChoice choice in models)
            {
                MenuRow row = MenuRow.Choice(choice.Name, string.Empty, choice.InUse, string.Empty, choice.AutomationId, choice.AccessibleName);
                row.IsEnabled = canChoose;
                string id = choice.Id;
                row.Run = () => sheet.Close(() => choose(id, null));
                page.Children.Add(row);
            }
        }

        return page;
    }

    /// <summary>For a model whose thinking is a plain on and off: a row with a switch, which sends the level it turns to.</summary>
    public Grid ThinkingSwitch(bool canChoose)
    {
        ReasoningLevels reasoning = choices.Reasoning;
        var toggle = new ToggleSwitch
        {
            Style = (Style)Application.Current.Resources["Ag1Switch"],
            IsOn = choices.EffortIndex == 1,
            IsEnabled = canChoose,
            OnContent = string.Empty,
            OffContent = string.Empty,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        AutomationProperties.SetAutomationId(toggle, "composer.model.thinking");
        AutomationProperties.SetName(toggle, "Thinking");
        toggle.Toggled += (_, _) =>
        {
            if (choices.InUse is { } profile)
            {
                string key = reasoning.Levels[toggle.IsOn ? 1 : 0].Key;
                choose(profile, key);
            }
        };
        var row = new Grid { Height = 32, Padding = new Thickness(12, 0, 8, 0) };
        row.Children.Add(MenuRow.Text("Thinking", "Ag1TextUi", "Ag1ForegroundBrush"));
        row.Children.Add(toggle);
        return row;
    }

    /// <summary>The Ultra switch: several agents plan, build and check the session's next turns; its one line of what it costs.</summary>
    public StackPanel UltraSwitch(SessionItem session, bool canChoose)
    {
        var toggle = new ToggleSwitch
        {
            Style = (Style)Application.Current.Resources["Ag1Switch"],
            IsOn = session.Facts.Ultra,
            IsEnabled = canChoose,
            OnContent = string.Empty,
            OffContent = string.Empty,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        AutomationProperties.SetAutomationId(toggle, "composer.model.ultra");
        AutomationProperties.SetName(toggle, "Ultra: several agents plan, build and check the work. Uses more of your model.");
        toggle.Toggled += (_, _) => ultra(toggle.IsOn);
        var row = new Grid { Height = 32, Padding = new Thickness(12, 0, 8, 0) };
        row.Children.Add(MenuRow.Text("Ultra", "Ag1TextUi", "Ag1ForegroundBrush"));
        row.Children.Add(toggle);
        TextBlock helper = MenuRow.Text("Several agents plan, build and check the work. Uses more of your model.", "Ag1TextCaption", "Ag1MutedForegroundBrush");
        helper.TextWrapping = TextWrapping.Wrap;
        helper.Margin = new Thickness(12, 0, 12, 8);
        var block = new StackPanel();
        block.Children.Add(row);
        block.Children.Add(helper);
        return block;
    }
}
