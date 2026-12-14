using Ag1.Domain.Policy;

namespace Ag1.Domain.StateMachines;

/// <summary>
/// The goal phase machine of design spec §7.3.5 as a pure function (plan revision 43, G1). Every pair not listed is
/// illegal. A goal waiting for the user's review is not abandoned: only the user accepts or returns it (R1, as the
/// journal holds, schema 6 D1).
/// </summary>
public static class GoalMachine
{
    /// <summary>Returns the phase that follows <paramref name="phase"/> under <paramref name="trigger"/>.</summary>
    public static Transition<GoalPhase> Next(GoalPhase phase, GoalTrigger trigger) => (phase, trigger) switch
    {
        (GoalPhase.Draft, GoalTrigger.StartDirect) => To(GoalPhase.Executing),
        (GoalPhase.Draft, GoalTrigger.StartPlanFirst) => To(GoalPhase.Planning),
        (GoalPhase.Planning, GoalTrigger.SubmitPlan) => To(GoalPhase.PlanSubmitted),
        (GoalPhase.PlanSubmitted, GoalTrigger.AcceptPlan) => To(GoalPhase.Executing),
        (GoalPhase.PlanSubmitted, GoalTrigger.RejectPlan) => To(GoalPhase.Planning),
        (GoalPhase.Executing, GoalTrigger.Verify) => To(GoalPhase.Verifying),
        (GoalPhase.Verifying, GoalTrigger.Execute) => To(GoalPhase.Executing),
        (GoalPhase.Verifying, GoalTrigger.Commit) => To(GoalPhase.Committing),
        (GoalPhase.Committing, GoalTrigger.Complete) => To(GoalPhase.Completed),
        (GoalPhase.Committing, GoalTrigger.RequireReview) => To(GoalPhase.ReviewRequired),
        (GoalPhase.Committing, GoalTrigger.RejectCommit) => To(GoalPhase.Executing),
        (GoalPhase.Executing or GoalPhase.Verifying, GoalTrigger.Stall) => To(GoalPhase.Stalled),
        (GoalPhase.Stalled, GoalTrigger.Resume) => To(GoalPhase.Executing),
        (GoalPhase.ReviewRequired, GoalTrigger.AcceptReview) => To(GoalPhase.Completed),
        (GoalPhase.ReviewRequired, GoalTrigger.ReturnReview) => To(GoalPhase.Executing),
        (GoalPhase.Draft or GoalPhase.Planning or GoalPhase.PlanSubmitted or GoalPhase.Executing or GoalPhase.Verifying or GoalPhase.Committing or GoalPhase.Stalled, GoalTrigger.Abandon) =>
            To(GoalPhase.Abandoned),
        _ => Transition<GoalPhase>.Illegal(),
    };

    /// <summary>Whether no trigger can move a goal out of <paramref name="phase"/>.</summary>
    public static bool IsTerminal(GoalPhase phase) => phase is GoalPhase.Completed or GoalPhase.Abandoned;

    /// <summary>Whether a goal in <paramref name="phase"/> is planned: every operation runs in the read-only tier (G3).</summary>
    public static bool IsPlanned(GoalPhase phase) => phase is GoalPhase.Planning or GoalPhase.PlanSubmitted;

    private static Transition<GoalPhase> To(GoalPhase phase) => Transition<GoalPhase>.To(phase);
}
