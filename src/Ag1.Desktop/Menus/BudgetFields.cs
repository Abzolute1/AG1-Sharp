using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Goals;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Menus;

/// <summary>
/// A goal's four limits as quiet text fields (row D-P8-115), shared by Goal options' Custom and the tracker's Add more: tokens, hours of
/// work, tool calls and model requests, each kept when it loses the keyboard. A field left empty has no limit, and its placeholder says so;
/// one that holds no number goes back to what was there.
/// </summary>
internal static class BudgetFields
{
    /// <summary>
    /// The fields for <paramref name="start"/>, their automation ids under <paramref name="id"/>; <paramref name="changed"/> is given how a
    /// field changes the budgets as they stand when it loses the keyboard.
    /// </summary>
    public static Grid Build(GoalBudgetBody start, string id, Action<Func<GoalBudgetBody, GoalBudgetBody>> changed)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(changed);
        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 6, Margin = new Thickness(12, 4, 12, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
        (string Label, string Key, string Text, Func<string, GoalBudgetBody, GoalBudgetBody> Read)[] fields =
        [
            ("Tokens", "tokens", GoalNumbers.WholeText(start.Tokens), static (typed, budgets) => budgets with { Tokens = GoalNumbers.Field(typed, GoalNumbers.Whole, budgets.Tokens) }),
            ("Hours of work", "hours", GoalNumbers.HoursText(start.WallClockMs), static (typed, budgets) => budgets with { WallClockMs = GoalNumbers.Field(typed, GoalNumbers.Hours, budgets.WallClockMs) }),
            ("Tool calls", "tools", GoalNumbers.WholeText(start.ToolCalls), static (typed, budgets) => budgets with { ToolCalls = GoalNumbers.Field(typed, GoalNumbers.Count, budgets.ToolCalls) }),
            ("Model requests", "requests", GoalNumbers.WholeText(start.ModelRequests), static (typed, budgets) => budgets with { ModelRequests = GoalNumbers.Field(typed, GoalNumbers.Count, budgets.ModelRequests) }),
        ];
        for (int index = 0; index < fields.Length; index++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            (string label, string key, string text, Func<string, GoalBudgetBody, GoalBudgetBody> read) = fields[index];
            TextBlock name = MenuRow.Text(label, "Ag1TextCaption", "Ag1SoftForegroundBrush");
            Grid.SetRow(name, index);
            grid.Children.Add(name);
            TextBox box = GoalOptionsPage.Field(text, id + "." + key, label + ", empty for no limit");
            box.PlaceholderText = GoalNumbers.NoLimitWords;
            ToolTipService.SetToolTip(box, "Leave empty for no limit");
            box.GotFocus += (_, _) => box.SelectAll();
            box.LostFocus += (_, _) => changed(budgets => read(box.Text, budgets));
            Grid.SetRow(box, index);
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
        }

        AutomationProperties.SetAutomationId(grid, id);
        return grid;
    }
}
