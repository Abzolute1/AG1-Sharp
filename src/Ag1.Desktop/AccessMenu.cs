using System.ComponentModel;
using Ag1.Desktop.Menus;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>
/// The access menu under the composer (C33; v11, stage D), in the model menu's small-menu language: each level the Host offers under an
/// honest name with one muted line of what it does, the one that holds checked, then Plan, which arms the next message to start a
/// plan-first goal, and Goal, which arms it to start a goal that works at once, with Goal options one click under it (row D-P8-87). The policy's modes are changed through <c>policy.set</c>, which the Host asks about in the approval sheet; the chip
/// follows what the Host answers. A session started in a mode of its own keeps it for its life (B-P3-07): the menu says so and offers
/// Plan only. The levels come from <see cref="AccessLevel.Offered"/>, so the owner's new levels appear when the Host offers them.
/// </summary>
internal sealed class AccessMenu
{
    private readonly ShellViewModel _shell;
    private readonly ComposerParts _parts;
    private readonly Action<string> _showPage;
    private readonly Func<bool> _priced;
    private readonly MenuSheet _sheet;
    private readonly Presentation.TaskPane.PanelMemory _memory = Presentation.TaskPane.PanelMemory.Load(Presentation.TaskPane.PanelMemory.FileIn(SingleInstance.DataDirectory()));
    private readonly Presentation.Goals.GoalChoices _goals = Presentation.Goals.GoalChoices.Load(Presentation.Goals.GoalChoices.FileIn(SingleInstance.DataDirectory()));
    private ModeViewModel? _mode;
    private bool _choosing;

    public AccessMenu(ShellViewModel shell, ComposerParts parts, Action<string> showPage, Func<bool> priced)
    {
        _shell = shell;
        _parts = parts;
        _showPage = showPage;
        _priced = priced;
        _sheet = new MenuSheet(parts.AccessButton, parts.Card, Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedLeft, MenuSheet.Wide, Page);
        shell.PropertyChanged += OnShellChanged;
        Follow();
    }

    /// <summary>What the next message starts besides a turn: <see cref="AccessLevel.PlanKey"/>, <see cref="AccessLevel.GoalKey"/>, or null.</summary>
    public string? Next { get; private set; }

    /// <summary>Whether the next message starts a plan-first goal.</summary>
    public bool PlanArmed => string.Equals(Next, AccessLevel.PlanKey, StringComparison.Ordinal);

    /// <summary>
    /// The goal options chosen for the selected session's folder; for a folder never chosen for, what the Host's rule gives the session's
    /// model: Standard when it is paid for, No limit otherwise (row D-P8-115).
    /// </summary>
    public Presentation.Goals.GoalChoice GoalChoice => _goals.For(_shell.SelectedSession?.WorkspaceId, _priced());

    /// <summary>What the chip says now, for the palette's "Switch access level…".</summary>
    public string Label => _parts.AccessLabel.Text;

    /// <summary>A message was sent: Plan held for that one message only.</summary>
    public void Sent()
    {
        Next = null;
        Show();
    }

    /// <summary>Opens the menu from its chip, with the keyboard in it.</summary>
    public void Open() => _sheet.Open();

    /// <summary>The mode that holds for the selected session: its own, else the policy's; empty when neither is known.</summary>
    private string Current => _shell.SelectedSession?.Mode ?? _mode?.Mode ?? string.Empty;

    /// <summary>Whether the selected session keeps a mode of its own, which the policy does not change.</summary>
    private bool OwnMode => _shell.SelectedSession?.Mode is not null;

    private void OnShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ShellViewModel.ModePage))
        {
            Follow();
        }
        else if (args.PropertyName is nameof(ShellViewModel.SelectedSession))
        {
            Show();
        }
    }

    /// <summary>Follows the shell's mode page while it is the shell's, and lets the one before it go (D20).</summary>
    private void Follow()
    {
        if (ReferenceEquals(_mode, _shell.ModePage))
        {
            Show();
            return;
        }

        if (_mode is { } old)
        {
            old.PropertyChanged -= OnModeChanged;
        }

        _mode = _shell.ModePage;
        if (_mode is { } mode)
        {
            mode.PropertyChanged += OnModeChanged;
        }

        Show();
    }

    private void OnModeChanged(object? sender, PropertyChangedEventArgs args)
    {
        Show();
        if (_choosing && sender is ModeViewModel { IsBusy: false } mode && string.Equals(args.PropertyName, nameof(ModeViewModel.Note), StringComparison.Ordinal))
        {
            _choosing = false;
            if (mode.Note.StartsWith("Nothing changed", StringComparison.Ordinal) || mode.Note.StartsWith("The change could not", StringComparison.Ordinal))
            {
                PickerMenus.Refused(_parts.AccessButton, "The access was not changed.", mode.Note);
            }
        }
    }

    private void Show()
    {
        string label = AccessLevel.LabelOf(Current, Next);
        _parts.AccessLabel.Text = label.Length > 0 ? label : "Access";
        bool full = string.Equals(Next ?? Current, AccessLevel.FullAccessKey, StringComparison.Ordinal);
        _parts.AccessLabel.Foreground = (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources[full ? "Ag1WarningBrush" : "Ag1MutedForegroundBrush"];
        AutomationProperties.SetName(_parts.AccessButton, "Access: " + _parts.AccessLabel.Text + (OwnMode && Next is null ? ", this session's own" : string.Empty));
    }

    /// <summary>The menu: why the levels are off when they are, each level the Host offers, a hairline, Plan, and the way to Settings.</summary>
    private StackPanel Page()
    {
        var page = new StackPanel();
        string current = Next ?? Current;
        bool closed = _shell.SelectedSession is { IsClosed: true };
        // A session's own level is changed with session.mode.set (2026-12-03); a Host before it lets a session keep the one it started with.
        bool perSession = _mode?.Levels is not null && _shell.SelectedSession is not null;
        bool canChange = (perSession || !OwnMode) && _mode is { CanChange: true };
        if (OwnMode && !perSession)
        {
            page.Children.Add(MenuRow.Note("This session keeps the access it started with", "composer.access.own"));
        }
        else if (_mode is { CanChange: false, IsBusy: false })
        {
            page.Children.Add(MenuRow.Note("Only the owner's window can change the access", "composer.access.not-owner"));
        }

        foreach (AccessLevel level in AccessLevel.For(_mode?.Levels ?? AccessLevel.HostModes))
        {
            if (!level.IsMode)
            {
                page.Children.Add(MenuRow.Rule());
            }

            AccessLevel picked = level;
            MenuRow row = MenuRow.Described(level.Label, level.Description, string.Equals(level.Key, current, StringComparison.Ordinal), level.AutomationId, level.Label + ": " + level.Description);
            row.IsEnabled = !closed && (!level.IsMode || canChange);
            row.Run = picked.NeedsConfirmation && !_memory.FullAccessConfirmed && !string.Equals(picked.Key, current, StringComparison.Ordinal)
                ? () => _sheet.Push(Confirmation(picked))
                : () => _sheet.Close(() => Faults.Run(() => ChooseAsync(picked)));
            page.Children.Add(row);
            if (string.Equals(level.Key, AccessLevel.GoalKey, StringComparison.Ordinal))
            {
                // Goal options, one click from Goal: what done means and the budget, kept for the folder (row D-P8-87).
                Presentation.Goals.GoalChoice choice = GoalChoice;
                MenuRow options = MenuRow.Opener("Goal options", choice.IsCustom ? "Custom" : Presentation.Goals.GoalPreset.Of(choice.Preset).Label, "composer.goal.options", "Goal options: " + choice.Summary);
                options.IsEnabled = !closed;
                options.Run = () => _sheet.Push(Options(choice, focusCriteria: true));
                page.Children.Add(options);
            }
        }

        page.Children.Add(MenuRow.Rule());
        MenuRow settings = MenuRow.Action("Access settings…", "composer.access.settings");
        settings.Run = () => _sheet.Close(() => _showPage("access"));
        page.Children.Add(settings);
        return page;
    }

    /// <summary>The Goal options page for <paramref name="choice"/>, kept for the selected session's folder as it changes.</summary>
    private StackPanel Options(Presentation.Goals.GoalChoice choice, bool focusCriteria)
    {
        string? folder = _shell.SelectedSession?.WorkspaceId;
        return GoalOptionsPage.Build(
            choice,
            changed => _goals.Set(folder, changed),
            changed =>
            {
                _goals.Set(folder, changed);
                _sheet.Push(Options(changed, focusCriteria: false));
            },
            _sheet.Pop,
            () => _sheet.Close(() =>
            {
                Next = AccessLevel.GoalKey;
                Show();
            }),
            focusCriteria);
    }

    /// <summary>The one confirmation before Full access is first chosen, in the menu itself: what it means, then choose it or go back.</summary>
    private StackPanel Confirmation(AccessLevel level)
    {
        var page = new StackPanel();
        MenuRow back = MenuRow.Back("Full access", "composer.access.confirm.back");
        back.Run = _sheet.Pop;
        page.Children.Add(back);
        page.Children.Add(MenuRow.Note(AccessLevel.FullAccessWarning, "composer.access.confirm.words"));
        MenuRow confirm = MenuRow.Action("Use Full access", "composer.access.confirm");
        confirm.Run = () =>
        {
            _memory.FullAccessConfirmed = true;
            _sheet.Close(() => Faults.Run(() => ChooseAsync(level)));
        };
        page.Children.Add(confirm);
        return page;
    }

    private async Task ChooseAsync(AccessLevel level)
    {
        if (!level.IsMode)
        {
            Next = level.Key;
            Show();
            return;
        }

        Next = null;
        Show();
        if (_mode?.Levels is not null && _shell.SelectedSession is { } session)
        {
            // The session's own level, which counts from its next action; the Host asks in the approval sheet when it is looser.
            if (!string.Equals(Current, level.Key, StringComparison.Ordinal) && !await _shell.Care.SetModeAsync(session.SessionId, level.Key).ConfigureAwait(true))
            {
                PickerMenus.Refused(_parts.AccessButton, "The access was not changed.", _shell.Care.Notice ?? string.Empty);
            }

            return;
        }

        if (_mode is { } mode && !string.Equals(mode.Mode, level.Key, StringComparison.Ordinal))
        {
            // The Host asks in the approval sheet and decides; the chip follows the mode it answers with, and a refusal is said beside
            // the chip once the page has its words (OnModeChanged).
            _choosing = true;
            await mode.SetAsync(level.Key, CancellationToken.None).ConfigureAwait(true);
        }
    }
}
