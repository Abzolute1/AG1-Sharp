using System.Collections.ObjectModel;
using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// One plan's text as the Plans tab shows it (plan revision 81, design notes C26), as the Host's
/// <c>plan.read</c> gives it when the user asks to read it. The text is the model's and never trusted.
/// </summary>
/// A plan drafted in the journal (plan-first slice 2) names each step itself (<c>S1: …</c>) and keeps its decisions; those steps are
/// shown as named, each with where it stands (<see cref="PlanStepLine"/>), and the decisions under them, where a plan of the older
/// form has its steps numbered here. A plan revised while the goal works it is shown as revised, with its version and why.
public sealed partial class PlanPane : ObservableObject
{
    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;
    private readonly SessionId _sessionId;
    private string _asked = string.Empty;

    public PlanPane(HostConnection connection, IUiDispatcher ui, SessionId sessionId)
    {
        _connection = connection;
        _ui = ui;
        _sessionId = sessionId;
    }

    /// <summary>The plan's title; empty until one is read.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>Where it stands, in words.</summary>
    [ObservableProperty]
    public partial string StateWords { get; private set; } = string.Empty;

    /// <summary>Why it could not be read; empty otherwise.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = string.Empty;

    /// <summary>Where the plan's latest revision left it: "Version 2, revised: why"; empty while it has none.</summary>
    [ObservableProperty]
    public partial string RevisionWords { get; private set; } = string.Empty;

    /// <summary>Its steps, each with where it stands.</summary>
    public ObservableCollection<PlanStepLine> Steps { get; } = [];

    /// <summary>The decisions it keeps, each with its own name (<c>D1: …</c>).</summary>
    public ObservableCollection<string> Decisions { get; } = [];

    /// <summary>The risks it names.</summary>
    public ObservableCollection<string> Risks { get; } = [];

    /// <summary>How its result will be verified.</summary>
    public ObservableCollection<string> Verification { get; } = [];

    /// <summary>Whether a plan is shown.</summary>
    public bool HasPlan => Title.Length > 0;

    /// <summary>Whether a revision changed it.</summary>
    public bool HasRevision => RevisionWords.Length > 0;

    /// <summary>Whether it keeps decisions.</summary>
    public bool HasDecisions => Decisions.Count > 0;

    /// <summary>Whether it names risks.</summary>
    public bool HasRisks => Risks.Count > 0;

    /// <summary>Whether it says how it will be verified.</summary>
    public bool HasVerification => Verification.Count > 0;

    /// <summary>Whether the read failed.</summary>
    public bool HasProblem => Problem.Length > 0;

    /// <summary>What a plan's state reads as.</summary>
    public static string WordsOf(PlanBody plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.State switch
        {
            PlanStates.Accepted => "Accepted by the owner.",
            PlanStates.Rejected when plan.Reason is { Length: > 0 } reason => "Rejected: " + reason,
            PlanStates.Rejected => "Rejected by the owner.",
            _ => "Waiting for the owner's answer.",
        };
    }

    /// <summary>Reads the plan <paramref name="planId"/> from the Host and shows it; the latest choice wins.</summary>
    public async Task ShowAsync(string planId, CancellationToken cancellationToken)
    {
        _asked = planId;
        try
        {
            PlanBody plan = await _connection.CallAsync<PlanReadBody, PlanBody>(UiMethods.PlanRead, new PlanReadBody(_sessionId, PlanId.Parse(planId)), cancellationToken).ConfigureAwait(false);
            _ui.Post(() =>
            {
                if (string.Equals(_asked, planId, StringComparison.Ordinal))
                {
                    Show(plan, string.Empty);
                }
            });
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException or OperationCanceledException or FormatException)
        {
            _ui.Post(() =>
            {
                if (string.Equals(_asked, planId, StringComparison.Ordinal))
                {
                    Show(null, "The background service could not read the plan: " + failed.Message);
                }
            });
        }
    }

    private void Show(PlanBody? plan, string problem)
    {
        Problem = problem;
        Title = plan?.Title is { Length: > 0 } title ? title : plan is null ? string.Empty : "(untitled plan)";
        StateWords = plan is null ? string.Empty : WordsOf(plan);
        RevisionWords = plan?.Version is { } version
            ? string.Create(CultureInfo.CurrentCulture, $"Version {version}, revised: {plan.Revised}")
            : string.Empty;
        Steps.Clear();
        foreach (PlanStepLine step in PlanStepLine.Of(plan?.Steps, plan?.Checks))
        {
            Steps.Add(step);
        }

        Fill(Decisions, plan?.Decisions, bulleted: false);
        Fill(Risks, plan?.Risks);
        Fill(Verification, plan?.Verification);
        OnPropertyChanged(nameof(HasPlan));
        OnPropertyChanged(nameof(HasRevision));
        OnPropertyChanged(nameof(HasDecisions));
        OnPropertyChanged(nameof(HasRisks));
        OnPropertyChanged(nameof(HasVerification));
        OnPropertyChanged(nameof(HasProblem));
    }

    private static void Fill(ObservableCollection<string> shown, IReadOnlyList<string>? lines, bool bulleted = true)
    {
        shown.Clear();
        foreach (string line in lines ?? [])
        {
            shown.Add(bulleted ? "• " + line : line);
        }
    }
}
