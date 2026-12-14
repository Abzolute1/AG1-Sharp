namespace Ag1.Domain.Policy;

/// <summary>Why an action is not permitted. The model is told the reason code and nothing else.</summary>
public enum DenyReason
{
    /// <summary>Never a reason; the value of an unset field.</summary>
    None = 0,

    /// <summary>F-3: while a goal is being planned only reading is permitted.</summary>
    PlanningPhase,

    /// <summary>F-6: the budget that remains is kept for verification (the plan's <c>BudgetReserved</c>).</summary>
    VerificationBudgetOnly,

    /// <summary>F-7: the action would be asked, and nobody is there to answer.</summary>
    Headless,

    /// <summary>The session's mode does not permit this effect.</summary>
    ReadOnlyMode,

    /// <summary>The action declares no effect the policy knows.</summary>
    UndeclaredEffect,

    /// <summary>The session's level keeps every command contained: Locked down, read only and autonomous never run one with the user's rights.</summary>
    Contained,
}
