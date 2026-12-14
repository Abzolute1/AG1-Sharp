namespace Ag1.Domain.Policy;

/// <summary>The outcome of a policy decision: permission, a question for the user, or a denial.</summary>
public abstract record PolicyDecision
{
    private PolicyDecision()
    {
    }

    /// <summary>The one value that means the action may run without asking.</summary>
    public static PolicyDecision Allowed { get; } = new Allow();

    /// <summary>The action may run.</summary>
    public sealed record Allow : PolicyDecision;

    /// <summary>The user must approve the action first.</summary>
    /// <param name="Reason">Why it is asked.</param>
    public sealed record Ask(AskReason Reason) : PolicyDecision;

    /// <summary>The action may not run.</summary>
    /// <param name="Reason">Why it is denied.</param>
    public sealed record Deny(DenyReason Reason) : PolicyDecision;
}
