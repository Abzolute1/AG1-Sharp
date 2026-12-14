using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// The review of a directory server, opened in place under its row (the v13 board; AG1W's "Nothing connects until you review the
/// setup"): what it does, each way it connects (one not offered in this version says why, in the Host's words), what it needs typed in
/// (a secret in a box that never shows it and is emptied once sent), how it would run on this PC with each choice's risk in one line (a
/// choice not available is shown with the Host's reason, never hidden), what the agent would get, then "Add and test". The Host asks the
/// owner in the approval sheet before anything is installed or connected.
/// </summary>
internal static class McpReviewPart
{
    /// <summary>The review of <paramref name="detail"/>, for <paramref name="model"/>.</summary>
    public static StackPanel Make(McpCatalogViewModel model, McpCatalogDetailBody detail)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(detail);
        var pane = new StackPanel { Spacing = 16, Padding = new Thickness(60, 4, 16, 16) };
        AutomationProperties.SetAutomationId(pane, "mcp.catalog.review");
        AutomationProperties.SetName(pane, "Review " + detail.Entry.Name);
        pane.Children.Add(Words(detail.About));
        var inputs = new StackPanel { Spacing = 12 };
        var access = new StackPanel { Spacing = 6 };
        var boxes = new Dictionary<string, Func<string>>(StringComparer.Ordinal);
        McpCatalogOptionBody? chosen = detail.Options.FirstOrDefault(static option => option.Supported);
        string? accessChosen = null;

        void ShowOption(McpCatalogOptionBody option)
        {
            chosen = option;
            boxes.Clear();
            inputs.Children.Clear();
            foreach (McpCatalogInputBody input in option.Inputs)
            {
                inputs.Children.Add(Input(input, boxes));
            }

            if (option.Needs is { Length: > 0 } needs)
            {
                inputs.Children.Add(Help("This PC still needs " + needs.TrimEnd('.') + "."));
            }

            access.Children.Clear();
            accessChosen = null;
            if (option.Access.Count > 0)
            {
                access.Children.Add(Label("How it runs on this PC"));
                var choices = new StackPanel { Spacing = 6 };
                foreach (McpCatalogAccessBody way in option.Access)
                {
                    RadioButton run = Choice(way.Label, way.Available ? way.Risk : way.Risk + " Not available: " + (way.Why ?? "not in this version.").TrimEnd('.') + ".", "mcp.catalog.access", "mcp.catalog.access." + way.Id, way.Available);
                    run.IsChecked = way.Available && (way.Recommended || accessChosen is null);
                    accessChosen = run.IsChecked == true ? way.Id : accessChosen;
                    run.Checked += (_, _) => accessChosen = way.Id;
                    choices.Children.Add(run);
                }

                access.Children.Add(choices);
            }
        }

        pane.Children.Add(Label("How it connects"));
        var ways = new StackPanel { Spacing = 6 };
        foreach (McpCatalogOptionBody option in detail.Options)
        {
            string line = option.Supported ? option.Summary : option.Summary.TrimEnd('.') + ". " + (option.Unsupported ?? "Not offered in this version.");
            RadioButton way = Choice(option.Label, line, "mcp.catalog.option", "mcp.catalog.option." + option.Id, option.Supported);
            way.IsChecked = ReferenceEquals(option, chosen);
            way.Checked += (_, _) => ShowOption(option);
            ways.Children.Add(way);
        }

        pane.Children.Add(ways);
        pane.Children.Add(inputs);
        pane.Children.Add(access);
        if (chosen is not null)
        {
            ShowOption(chosen);
        }

        pane.Children.Add(Tools(detail));
        if (detail.Review.Length > 0)
        {
            pane.Children.Add(Help(detail.Review));
        }

        pane.Children.Add(Actions(model, () => chosen, () => accessChosen, boxes));
        return pane;
    }

    private static Grid Actions(McpCatalogViewModel model, Func<McpCatalogOptionBody?> chosen, Func<string?> access, Dictionary<string, Func<string>> boxes)
    {
        var add = new Button { Style = SettingsParts.Style("Ag1SettingsPrimary"), Content = "Add and test", IsEnabled = model.CanChange && chosen() is not null && !model.IsBusy };
        var cancel = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Cancel" };
        AutomationProperties.SetAutomationId(add, "mcp.catalog.review.add");
        AutomationProperties.SetName(add, "Add and test this server; AG1 Sharp asks you first");
        AutomationProperties.SetAutomationId(cancel, "mcp.catalog.review.cancel");
        add.Click += (_, _) =>
        {
            if (chosen() is not { } option)
            {
                return;
            }

            // Read once and sent; the secret boxes are emptied by the page being made again.
            Dictionary<string, string> values = boxes.Select(static pair => (pair.Key, Value: pair.Value())).Where(static pair => pair.Value.Length > 0).ToDictionary(static pair => pair.Key, static pair => pair.Value, StringComparer.Ordinal);
            add.IsEnabled = false;
            Faults.Run(async () =>
            {
                if (await model.AddAsync(option.Id, access(), values, CancellationToken.None).ConfigureAwait(true))
                {
                    model.Close();
                }
                else
                {
                    add.IsEnabled = true;
                }
            });
        };
        cancel.Click += (_, _) => model.Close();
        var line = new Grid { ColumnSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.Children.Add(add);
        Grid.SetColumn(cancel, 1);
        line.Children.Add(cancel);
        TextBlock quiet = Help("Nothing connects until you add it.");
        quiet.HorizontalAlignment = HorizontalAlignment.Right;
        quiet.VerticalAlignment = VerticalAlignment.Center;
        quiet.Margin = new Thickness(0);
        Grid.SetColumn(quiet, 2);
        line.Children.Add(quiet);
        return line;
    }

    /// <summary>One input: a secret in a box that never shows it, a choice of the Host's values, or words.</summary>
    private static StackPanel Input(McpCatalogInputBody input, Dictionary<string, Func<string>> boxes)
    {
        var part = new StackPanel();
        part.Children.Add(Label(input.Name + (input.Required ? string.Empty : ", if you have one")));
        FrameworkElement field;
        if (input.Secret)
        {
            var box = new PasswordBox { Style = SettingsParts.Style("Ag1SettingsField"), Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
            boxes[input.Name] = () =>
            {
                string value = box.Password;
                box.Password = string.Empty;
                return value;
            };
            field = box;
        }
        else if (input.Choices is { Count: > 0 } choices)
        {
            var box = new ComboBox { Style = SettingsParts.Style("Ag1SettingsComboBox"), ItemsSource = choices, Width = 320, HorizontalAlignment = HorizontalAlignment.Left, SelectedItem = input.Default ?? choices[0] };
            boxes[input.Name] = () => box.SelectedItem as string ?? string.Empty;
            field = box;
        }
        else
        {
            var box = new TextBox { Style = SettingsParts.Style("Ag1SettingsTextBox"), Width = 320, HorizontalAlignment = HorizontalAlignment.Left, Text = input.Default ?? string.Empty };
            boxes[input.Name] = () => box.Text.Trim();
            field = box;
        }

        AutomationProperties.SetAutomationId(field, "mcp.catalog.input." + input.Name);
        AutomationProperties.SetName(field, input.Name + (input.Secret ? ", kept in Windows' credential vault and never shown again" : string.Empty));
        part.Children.Add(field);
        string help = (input.Description ?? string.Empty) + (input.Secret ? (input.Description is null ? string.Empty : " ") + "Kept in Windows' credential vault. Never shown again, never given to a model." : string.Empty);
        if (help.Length > 0)
        {
            part.Children.Add(Help(help));
        }

        return part;
    }

    private static StackPanel Tools(McpCatalogDetailBody detail)
    {
        var part = new StackPanel { Spacing = 4 };
        TextBlock label = Label("What the agent gets");
        SettingsParts.Dotted(label, ["What the agent gets", detail.Tools.Count > 0 ? detail.Tools.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + (detail.Tools.Count == 1 ? " tool" : " tools") : string.Empty]);
        part.Children.Add(label);
        foreach (string tool in detail.Tools)
        {
            part.Children.Add(new TextBlock { Text = tool, Style = SettingsParts.Style("Ag1TextCodeSmall"), IsTextSelectionEnabled = true });
        }

        if (detail.ToolsNote.Length > 0)
        {
            part.Children.Add(Help(detail.ToolsNote));
        }

        return part;
    }

    private static RadioButton Choice(string name, string line, string group, string automationId, bool enabled)
    {
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = name, Style = SettingsParts.Style("Ag1SettingsName") });
        words.Children.Add(new TextBlock { Text = line, Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap });
        var choice = new RadioButton { Content = words, GroupName = group, IsEnabled = enabled };
        AutomationProperties.SetAutomationId(choice, automationId);
        AutomationProperties.SetName(choice, name + ": " + line);
        return choice;
    }

    private static TextBlock Label(string words) => new() { Text = words, Style = SettingsParts.Style("Ag1SettingsLabel"), Margin = new Thickness(0) };

    private static TextBlock Words(string words) => new() { Text = words, Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap };

    private static TextBlock Help(string words) => new() { Text = words, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0) };
}
