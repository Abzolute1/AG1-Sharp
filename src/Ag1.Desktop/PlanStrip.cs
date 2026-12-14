using System.ComponentModel;
using Ag1.Desktop.Presentation.Approvals;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>
/// The plan strip joined to the top of the composer (v11, stage D; Plan-v11): shown while a goal's plan of the selected session waits
/// for the owner's review, and only then. "Review…" puts the plan's approval in front, in the approval sheet, where it is read and
/// answered as every request is. "Send back with notes" denies it, which returns the goal to planning, and gives the keyboard to the
/// input with a hint to say what the plan should do differently. No other waiting state is drawn: an approval is never left waiting
/// unseen, since closing the sheet denies it.
/// </summary>
internal sealed class PlanStrip
{
    private readonly ShellViewModel _shell;
    private readonly Border _strip;
    private readonly TextBox _input;

    public PlanStrip(ShellViewModel shell, Border strip, Button review, Button sendBack, TextBox input)
    {
        ArgumentNullException.ThrowIfNull(shell);
        _shell = shell;
        _strip = strip;
        _input = input;
        review.Click += (_, _) => shell.Approvals.Review();
        sendBack.Click += (_, _) => Faults.Run(SendBackAsync);
        shell.Approvals.PropertyChanged += OnChanged;
        shell.PropertyChanged += OnChanged;
        Show();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ApprovalDesk.WaitingPlan) or nameof(ShellViewModel.SelectedSession))
        {
            _strip.DispatcherQueue.TryEnqueue(Show);
        }
    }

    private void Show()
    {
        bool waiting = _shell.Approvals.WaitingPlan is { Request.SessionId: { } session }
            && string.Equals(Ag1.Domain.Ids.TypedId.Format(session), _shell.SelectedSession?.SessionId, StringComparison.Ordinal);
        Visibility shown = waiting ? Visibility.Visible : Visibility.Collapsed;
        if (_strip.Visibility != shown)
        {
            _strip.Visibility = shown;
            if (waiting)
            {
                Motion.FadeIn(_strip);
            }
        }
    }

    private async Task SendBackAsync()
    {
        await _shell.Approvals.SendBackAsync(CancellationToken.None).ConfigureAwait(true);
        _input.PlaceholderText = "Say what the plan should do differently";
        _input.Focus(FocusState.Programmatic);
    }
}
