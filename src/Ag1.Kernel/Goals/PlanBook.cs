using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Goals;

/// <summary>
/// A goal's plan as its journal events state it (2026-12-10): the draft while it is planned, the plan put to the owner, the accepted
/// plan at its latest version and why each revision was made, and each step's checks. The draft and every version are in the events
/// themselves, so the harness shows the plan at every request without reading a blob, whatever the context archived. A goal planned
/// before drafts existed has no accepted plan here and works as it always did.
/// </summary>
internal sealed class PlanBook
{
    private readonly GoalId _goal;
    private readonly Dictionary<string, List<PlanStepChecked>> _checks = new(StringComparer.Ordinal);
    private readonly List<(int Version, string Reason)> _revisions = [];
    private PlanDocument? _submitted;

    public PlanBook(GoalId goal) => _goal = goal;

    /// <summary>The draft while the goal is planned: empty until the first step is added.</summary>
    public PlanDocument Draft { get; private set; } = PlanDocument.Empty;

    /// <summary>
    /// Why the plan last put to the owner was not accepted, while the goal plans again (2026-12-10): what the owner said, the harness's
    /// reason, or empty for an owner's plain no; null once another is submitted or one is accepted.
    /// </summary>
    public string? Rejection { get; private set; }

    /// <summary>The plan put to the owner and not yet answered; null when none is.</summary>
    public PlanDocument? Submitted => _submitted;

    /// <summary>The accepted plan, at its latest version; null until a plan with steps is accepted.</summary>
    public PlanDocument? Accepted { get; private set; }

    /// <summary>The accepted plan's id.</summary>
    public PlanId? AcceptedId { get; private set; }

    /// <summary>The accepted plan's version: 1 as accepted, one more for each revision.</summary>
    public int Version { get; private set; }

    /// <summary>Whether the accepted plan was accepted by the rule the owner chose, rather than by the owner.</summary>
    public bool ByRule { get; private set; }

    /// <summary>How many runs of the accepted plan's step checks have been recorded, of every step and version.</summary>
    public int Checks { get; private set; }

    /// <summary>Each revision of the accepted plan, with why.</summary>
    public IReadOnlyList<(int Version, string Reason)> Revisions => _revisions;

    /// <summary>Applies one event of the goal; an event of another goal changes nothing.</summary>
    public void Apply(EventPayload payload)
    {
        switch (payload)
        {
            case PlanDrafted drafted when drafted.GoalId == _goal:
                Draft = PlanDocument.Parse(Encoding.UTF8.GetBytes(drafted.Plan));
                break;
            case GoalPlanSubmitted submitted when submitted.GoalId == _goal:
                (_submitted, Rejection) = (Draft, null);
                break;
            case PlanRejected rejected when rejected.GoalId == _goal:
                (_submitted, Rejection) = (null, rejected.Reason ?? string.Empty);
                break;
            case PlanAccepted accepted when accepted.GoalId == _goal && _submitted is { Steps.Count: > 0 } plan:
                (Accepted, AcceptedId, Version, ByRule) = (plan, accepted.PlanId, 1, accepted.ByRule == true);
                _submitted = null;
                break;
            case PlanRevised revised when revised.GoalId == _goal && revised.PlanId == AcceptedId:
                PlanDocument before = Accepted!;
                Accepted = PlanDocument.Parse(Encoding.UTF8.GetBytes(revised.Plan));

                // A step whose check, files or exports a revision changed is checked anew: what its old check found no longer counts.
                foreach (PlanStep step in Accepted.Steps.Where(step => before.Step(step.Id) is { } was && Rechecks(was, step)))
                {
                    _checks.Remove(step.Id);
                }

                Version = revised.Version;
                _revisions.Add((revised.Version, revised.Reason));
                break;
            case PlanStepChecked checkedStep when checkedStep.GoalId == _goal && checkedStep.PlanId == AcceptedId:
                if (!_checks.TryGetValue(checkedStep.Step, out List<PlanStepChecked>? runs))
                {
                    runs = [];
                    _checks[checkedStep.Step] = runs;
                }

                runs.Add(checkedStep);
                Checks++;
                break;
        }
    }

    /// <summary>The latest run of the check of <paramref name="step"/>; null when it has not run.</summary>
    public PlanStepChecked? LastCheck(string step) => _checks.TryGetValue(step, out List<PlanStepChecked>? runs) ? runs[^1] : null;

    /// <summary>Whether a step's revision changes what its check judges: the check, its expected text, its verifier, its files or its exports.</summary>
    private static bool Rechecks(PlanStep was, PlanStep now) =>
        !string.Equals(was.Check, now.Check, StringComparison.Ordinal) || !string.Equals(was.Expect, now.Expect, StringComparison.Ordinal)
        || !string.Equals(was.Verifier, now.Verifier, StringComparison.Ordinal)
        || !was.Produces.SequenceEqual(now.Produces, StringComparer.Ordinal) || !was.Exports.SequenceEqual(now.Exports, StringComparer.Ordinal);

    /// <summary>How many runs of the check of <paramref name="step"/> have failed since it last passed.</summary>
    public int FailuresSincePass(string step) =>
        _checks.TryGetValue(step, out List<PlanStepChecked>? runs) ? runs.Count - 1 - runs.FindLastIndex(static run => run.Passed) : 0;
}
