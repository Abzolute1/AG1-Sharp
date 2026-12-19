using Ag1.Desktop.Presentation.Goals;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>
/// The goal tracker's host (plan revisions 165 and 171, rows D-P8-87 and D-P8-93): its parts are bound to the selected session's
/// <see cref="GoalTracker"/>; here are its actions. Keep going sends the harness's short request to go on as the owner's message;
/// Pause, Resume and Cancel are the tracker's, and Cancel asks once, in place, before it acts. At a limit (row D-P8-115), Add more opens
/// the four limits in place, in the quiet fields of Goal options, and Continue without limit resumes it with none. A long objective opens
/// to its whole text.
/// </summary>
internal sealed partial class GoalTrackerView : UserControl
{
    private bool _wholeObjective;
    private Ag1.Contracts.Ipc.GoalBudgetBody _more = new();

    public GoalTrackerView()
    {
        InitializeComponent();
    }

    /// <summary>The window's shared state; null until the window attaches it.</summary>
    internal ShellContext? Context { get; private set; }

    /// <summary>Attaches the window's state and wires the tracker's actions.</summary>
    internal void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        Details.Opening += (_, _) =>
        {
            if (XamlRoot is { } root)
            {
                DetailsScroll.Width = Math.Clamp(root.Size.Width - 56, 224, 376);
                DetailsScroll.MaxHeight = Math.Clamp(root.Size.Height - 140, 216, 520);
            }
        };
        Details.Closed += (_, _) => ResetDetails();
        ReviewAccept.Click += (_, _) => Review(accept: true);
        ReviewReturn.Click += (_, _) => Review(accept: false);
        // Leave the surface before a Host action can ask for an approval in the main window.
        foreach (Button action in (Button[])[KeepGoing, Resume, Pause, Unlimited])
        {
            action.Click += (_, _) => Details.Hide();
        }

        KeepGoing.Click += (_, _) => Faults.Run(() => context.Shell.Conversation?.SendAsync(GoalWords.KeepGoingPrompt) ?? Task.CompletedTask);
        Resume.Click += (_, _) => Faults.Run(() => context.Shell.TaskPane?.Goal.ResumeAsync(CancellationToken.None) ?? Task.CompletedTask);
        Pause.Click += (_, _) => Faults.Run(() => context.Shell.TaskPane?.Goal.PauseAsync(CancellationToken.None) ?? Task.CompletedTask);
        Unlimited.Click += (_, _) => Faults.Run(() => context.Shell.TaskPane?.Goal.ContinueWithoutLimitAsync(CancellationToken.None) ?? Task.CompletedTask);
        AddMore.Click += (_, _) => More(true);
        MoreBack.Click += (_, _) => More(false);
        MoreConfirm.Click += (_, _) =>
        {
            if (GoalNumbers.Problem(_more) is { } problem)
            {
                MoreProblem.Text = problem;
                AutomationProperties.SetName(MoreProblem, problem);
                MoreProblem.Visibility = Visibility.Visible;
                return;
            }

            Ag1.Contracts.Ipc.GoalBudgetBody limits = _more;
            More(false);
            Details.Hide();
            Faults.Run(() => context.Shell.TaskPane?.Goal.AddMoreAsync(limits, CancellationToken.None) ?? Task.CompletedTask);
        };
        Cancel.Click += (_, _) => Ask(true);
        CancelKeep.Click += (_, _) => Ask(false);
        CancelConfirm.Click += (_, _) =>
        {
            Ask(false);
            Faults.Run(() => context.Shell.TaskPane?.Goal.CancelAsync(CancellationToken.None) ?? Task.CompletedTask);
        };
        ObjectiveToggle.Click += (_, _) =>
        {
            _wholeObjective = !_wholeObjective;
            ShowObjective();
        };
        Objective.IsTextTrimmedChanged += (_, _) => ShowObjective();
        context.Shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(Presentation.Shell.ShellViewModel.TaskPane), StringComparison.Ordinal))
            {
                // Another session: its objective starts closed, and no question of the last one stays open.
                Details.Hide();
                ResetDetails();
            }
        };
        Bindings.Update();
    }

    private void ResetDetails()
    {
        _wholeObjective = false;
        Ask(false);
        More(false);
        ShowObjective();
        _ = DetailsScroll.ChangeView(null, 0, null, disableAnimation: true);
    }

    private void Review(bool accept)
    {
        if (Context?.Shell.TaskPane?.Review is { CanDecide: true } review)
        {
            Details.Hide();
            Faults.Run(() => review.DecideAsync(accept, CancellationToken.None));
        }
    }

    /// <summary>Shows or hides the one question before a cancel, with the keyboard on its safe answer.</summary>
    private void Ask(bool open)
    {
        CancelAsk.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Acts.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        if (open)
        {
            CancelKeep.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>
    /// Opens or closes Add more in place of the actions: the four limits, each first twice what it was so that as much again is added, a
    /// budget without a limit left without one, with the keyboard in the first field.
    /// </summary>
    private void More(bool open)
    {
        MorePanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Acts.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        MoreProblem.Visibility = Visibility.Collapsed;
        if (!open)
        {
            MoreFields.Content = null;
            return;
        }

        _more = GoalTracker.More(Context?.Shell.TaskPane?.Goal.Goal?.Limits ?? new());
        Grid fields = Menus.BudgetFields.Build(_more, "details.goal.more", change => _more = change(_more));
        fields.Margin = new Thickness(0);
        MoreFields.Content = fields;
        fields.Children.OfType<TextBox>().FirstOrDefault()?.Focus(FocusState.Programmatic);
    }

    /// <summary>The objective in six lines, or whole once opened; the toggle shows only when there is more to read.</summary>
    private void ShowObjective()
    {
        Objective.MaxLines = _wholeObjective ? 0 : 6;
        bool more = _wholeObjective || Objective.IsTextTrimmed;
        ObjectiveToggle.Visibility = more ? Visibility.Visible : Visibility.Collapsed;
        ObjectiveToggle.Content = _wholeObjective ? "Show less" : "Show all";
        AutomationProperties.SetName(ObjectiveToggle, _wholeObjective ? "Show less of the objective" : "Show the whole objective");
    }
}
