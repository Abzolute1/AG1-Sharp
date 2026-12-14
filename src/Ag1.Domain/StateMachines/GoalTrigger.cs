namespace Ag1.Domain.StateMachines;

/// <summary>What moves a goal from one phase to the next (design spec §7.3.5; plan revision 43, G1).</summary>
public enum GoalTrigger
{
    /// <summary>Never a trigger; the value of an unset field.</summary>
    None = 0,

    /// <summary>A goal of mode <c>Direct</c> starts.</summary>
    StartDirect,

    /// <summary>A goal of mode <c>PlanFirst</c> starts.</summary>
    StartPlanFirst,

    /// <summary>A plan is submitted for the user's answer.</summary>
    SubmitPlan,

    /// <summary>The user accepts the plan.</summary>
    AcceptPlan,

    /// <summary>The user rejects the plan, or its approval expired or was voided.</summary>
    RejectPlan,

    /// <summary>A verification begins.</summary>
    Verify,

    /// <summary>A change resumes the work.</summary>
    Execute,

    /// <summary>The completion transaction begins.</summary>
    Commit,

    /// <summary>The completion transaction completes the goal.</summary>
    Complete,

    /// <summary>The completion transaction needs the user's review.</summary>
    RequireReview,

    /// <summary>The completion transaction is rejected.</summary>
    RejectCommit,

    /// <summary>The goal stops making progress.</summary>
    Stall,

    /// <summary>The user resumes a stalled goal.</summary>
    Resume,

    /// <summary>The user accepts the review.</summary>
    AcceptReview,

    /// <summary>The user returns the review.</summary>
    ReturnReview,

    /// <summary>The goal is given up.</summary>
    Abandon,
}
