using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Settings → GitHub → What models may do: the level of every repository without its own, with its kinds of write folded under it, and
/// the two caps, "Models on this PC" and "Cloud models", worded so that a cap is plainly the most a model may ever do. Every change is the
/// whole table (<c>github.access.set</c>); the fold stays open as its settings change. Below them, the owner's switches (GitHub stage 2):
/// the guard after outside content, and whether commands run with full rights keep the owner's own GitHub sign-in. The co-author
/// switch is stored but not shown: nothing acts on it yet, and a switch that does nothing is not offered.
/// </summary>
internal sealed class GitHubAccessParts : StackPanel
{
    private const string CapLine = "Never more than this, whatever a repository allows.";

    private readonly StackPanel _rows = new();
    private readonly StackPanel _switches = new();
    private readonly TextBlock _explanation = SettingsParts.Foot(string.Empty);
    private readonly GitHubFold _classes;
    private GitHubConnectionViewModel? _model;
    private StackPanel? _classesHolder;

    public GitHubAccessParts()
    {
        _classes = new GitHubFold("Kinds of write under Read and write", "github.access.default.more", Classes);
        Children.Add(SettingsParts.Heading("What models may do"));
        Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsList"), Child = _rows });
        Children.Add(_explanation);
        AutomationProperties.SetAutomationId(_explanation, "github.access.explanation");
        Children.Add(SettingsParts.Heading("Guards and commits"));
        Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsList"), Child = _switches });
    }

    /// <summary>Shows <paramref name="model"/>'s table as it is now.</summary>
    public void Show(GitHubConnectionViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
        _rows.Children.Clear();
        if (model.Access is not { } table)
        {
            return;
        }

        Button every = SettingsControls.Dropdown(GitHubTable.LevelWords, GitHubTable.LevelIndex(table.Default), index => Faults.Run(() => model.SetDefaultAsync(GitHubTable.Levels[index], CancellationToken.None)), 150, "github.access.default", "What models may do in every repository without its own level");
        Grid head = SettingsParts.Setting("Every repository", "What models may do in a repository without its own level below.", every);
        head.Padding = new Thickness(head.Padding.Left, head.Padding.Top, head.Padding.Right, 0);
        var first = new StackPanel();
        first.Children.Add(head);
        _classes.Margin = new Thickness(16, 0, 16, 6);

        // The fold moves into the new group from the one it was in. Its Parent is not to be trusted for that: once the old group
        // has left the list, Parent no longer names it, the fold stays its child, and adding it here threw "already the child of
        // another element" (0x800F1000) inside a dispatcher callback, which ends the app. The group it was put in is kept instead.
        _ = _classesHolder?.Children.Remove(_classes);
        first.Children.Add(_classes);
        _classesHolder = first;
        _classes.Refresh();
        _rows.Children.Add(first);
        _rows.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsRule") });
        _rows.Children.Add(SettingsParts.Setting("Models on this PC", CapLine, Cap(model, table, local: true)));
        _rows.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsRule") });
        _rows.Children.Add(SettingsParts.Setting("Cloud models", CapLine, Cap(model, table, local: false)));
        _explanation.Text = GitHubAccountWords.Clean(table.Explanation, string.Empty);
        _explanation.Visibility = _explanation.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowSwitches(model, GitHubTable.SwitchesOf(table));
    }

    private void ShowSwitches(GitHubConnectionViewModel model, GitHubSwitchesBody switches)
    {
        _switches.Children.Clear();
        (string Which, bool On, string Title, string Line)[] rows =
        [
            ("askAfterOutside", switches.AskAfterOutside, "Ask before a model writes to another repository after it has read outside content", "Off: in Full access a model that has read an issue, a web page or a tool's answer writes to other repositories without asking. Standard still asks."),
            ("fullRightsSignIn", switches.FullRightsSignIn, "Commands run with my full rights may use my own git and GitHub CLI sign-in", "Off: such commands find no GitHub sign-in in git or the GitHub CLI. A seat belt, not a wall: they still run as you."),
        ];
        foreach ((string which, bool on, string title, string line) in rows)
        {
            if (_switches.Children.Count > 0)
            {
                _switches.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsRule") });
            }

            ToggleSwitch toggle = SettingsControls.Switch(on, "github.switch." + which, title, value => Faults.Run(() => model.SetSwitchAsync(which, value, CancellationToken.None)));
            _switches.Children.Add(SettingsParts.Setting(title, line, toggle));
        }
    }

    private StackPanel Classes()
    {
        if (_model is not { Access: { } table } model)
        {
            return new StackPanel();
        }

        return GitHubRuleParts.Classes(
            GitHubTable.DefaultClasses(table),
            string.Equals(table.Default, "write", StringComparison.Ordinal),
            "github.access.default.class",
            "every repository without its own level",
            (actionClass, setting) => Faults.Run(() => model.SetDefaultClassAsync(actionClass, setting, CancellationToken.None)));
    }

    private static Button Cap(GitHubConnectionViewModel model, GitHubAccessBody table, bool local) => SettingsControls.Dropdown(
        GitHubTable.CapWords,
        GitHubTable.CapIndex(table, local),
        index => Faults.Run(() => model.SetCapAsync(local, GitHubTable.Caps[index], CancellationToken.None)),
        150,
        local ? "github.access.local" : "github.access.cloud",
        local ? "The most the models on this PC may do in any repository" : "The most cloud models may do in any repository");
}
