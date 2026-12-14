using Ag1.Desktop.Presentation.Goals;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Menus;

/// <summary>
/// Goal options, a page of the access menu (plan revision 165, row D-P8-87), one click from Goal: what done means, one criterion per
/// line, and the budget, Standard, Long or Overnight with their numbers shown, No limit, or Custom, which opens four numbers of the owner's
/// own, each left empty for no limit (row D-P8-115).
/// Every part is optional; what is chosen is kept for the folder as it changes. "Use Goal for the next message" chooses Goal and closes
/// the menu. The page is the menu's own small-menu language: its rows, its notes, and the settings' text fields.
/// </summary>
internal sealed class GoalOptionsPage
{
    private readonly Action<GoalChoice> _changed;
    private readonly TextBox _criteria;
    private readonly TextBlock _problem;
    private GoalChoice _choice;

    private GoalOptionsPage(GoalChoice choice, Action<GoalChoice> changed)
    {
        _choice = choice;
        _changed = changed;
        _criteria = Field(choice.Criteria, "composer.goal.criteria", "What done means, one per line");
        _problem = MenuRow.Note(string.Empty, "composer.goal.problem");
    }

    /// <summary>
    /// The page for the folder's <paramref name="choice"/>; <paramref name="changed"/> keeps a new choice, <paramref name="rebuild"/> shows
    /// the page again for it, <paramref name="back"/> returns to the menu, and <paramref name="use"/> chooses Goal and closes the menu.
    /// </summary>
    public static StackPanel Build(GoalChoice choice, Action<GoalChoice> changed, Action<GoalChoice> rebuild, Action back, Action use, bool focusCriteria)
    {
        ArgumentNullException.ThrowIfNull(choice);
        var options = new GoalOptionsPage(choice, changed);
        return options.Page(rebuild, back, use, focusCriteria);
    }

    private StackPanel Page(Action<GoalChoice> rebuild, Action back, Action use, bool focusCriteria)
    {
        var page = new StackPanel();
        MenuRow backRow = MenuRow.Back("Goal options", "composer.goal.back");
        backRow.Run = () =>
        {
            Keep();
            back();
        };
        page.Children.Add(backRow);

        page.Children.Add(MenuRow.Heading("Done when"));
        _criteria.AcceptsReturn = true;
        _criteria.TextWrapping = TextWrapping.Wrap;
        _criteria.Height = double.NaN;
        _criteria.MinHeight = 64;
        _criteria.MaxHeight = 132;
        _criteria.VerticalContentAlignment = VerticalAlignment.Top;
        _criteria.Padding = new Thickness(10, 6, 8, 6);
        _criteria.Margin = new Thickness(12, 0, 12, 0);
        _criteria.PlaceholderText = "For example: the tests pass";
        _criteria.LostFocus += (_, _) => Keep();
        page.Children.Add(_criteria);
        page.Children.Add(MenuRow.Note("Optional, one per line. The goal also has to pass the folder's own checks.", "composer.goal.criteria.note"));

        page.Children.Add(MenuRow.Heading("Budget"));
        foreach (GoalPreset preset in GoalPreset.Offered)
        {
            string name = ReferenceEquals(preset, GoalPreset.NoLimit) ? preset.Label : preset.Label + " budget";
            MenuRow row = MenuRow.Described(preset.Label, preset.Line, string.Equals(_choice.Preset, preset.Key, StringComparison.Ordinal), "composer.goal.budget." + preset.Key, name + ": " + preset.Line);
            row.Run = () => rebuild(Typed() with { Preset = preset.Key, IsDefault = false });
            page.Children.Add(row);
        }

        // The advanced disclosure: Custom opens the four numbers under it.
        MenuRow custom = MenuRow.Described("Custom", _choice.IsCustom ? GoalPreset.Describe(_choice.Custom) : "Set each number yourself", _choice.IsCustom, "composer.goal.budget.custom", "Custom budget: set each number yourself");
        custom.Run = () => rebuild(Typed() with { Preset = GoalPreset.CustomKey, IsDefault = false });
        page.Children.Add(custom);
        if (_choice.IsCustom)
        {
            page.Children.Add(Numbers());
        }

        page.Children.Add(_problem);
        ShowProblem();
        page.Children.Add(MenuRow.Rule());
        MenuRow useRow = MenuRow.Action("Use Goal for the next message", "composer.goal.use");
        useRow.Run = () =>
        {
            Keep();
            use();
        };
        page.Children.Add(useRow);
        page.Tag = focusCriteria ? _criteria : null;
        return page;
    }

    /// <summary>The choice with the criteria as typed so far.</summary>
    private GoalChoice Typed() => _choice with { Criteria = _criteria.Text.ReplaceLineEndings("\n") };

    /// <summary>Keeps the choice as it stands, for the folder, and says what would stop it from starting a goal.</summary>
    private void Keep()
    {
        _choice = Typed();
        _changed(_choice);
        ShowProblem();
    }

    private void ShowProblem()
    {
        string problem = _choice.Problem ?? string.Empty;
        _problem.Text = problem;
        AutomationProperties.SetName(_problem, problem);
        _problem.Visibility = problem.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The four numbers of a custom budget, each kept when it loses the keyboard; one left empty has no limit (row D-P8-115).</summary>
    private Grid Numbers()
    {
        Grid grid = BudgetFields.Build(_choice.Custom, "composer.goal.custom", changed =>
        {
            _choice = Typed() with { Custom = changed(_choice.Custom) };
            Keep();
        });
        AutomationProperties.SetName(grid, "Custom budget");
        return grid;
    }

    /// <summary>A text field of the page in the settings' style, its keys kept from the menu's own: Backspace and the arrows edit the text.</summary>
    internal static TextBox Field(string text, string id, string name)
    {
        var box = new TextBox { Text = text, Style = (Style)Application.Current.Resources["Ag1SettingsTextBox"] };
        AutomationProperties.SetAutomationId(box, id);
        AutomationProperties.SetName(box, name);
        box.KeyDown += (_, args) =>
        {
            if (args.Key is Windows.System.VirtualKey.Back or Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Right
                or Windows.System.VirtualKey.Up or Windows.System.VirtualKey.Down or Windows.System.VirtualKey.Home or Windows.System.VirtualKey.End)
            {
                // The menu would take these to move between its rows or to go back; in a field they edit the text.
                args.Handled = true;
            }
        };
        return box;
    }
}
