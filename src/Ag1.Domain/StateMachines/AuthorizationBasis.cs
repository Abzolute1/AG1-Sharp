namespace Ag1.Domain.StateMachines;

/// <summary>What permitted an operation (design spec §7.3.3).</summary>
public enum AuthorizationBasis
{
    /// <summary>A policy rule allowed it without asking.</summary>
    Policy = 0,

    /// <summary>The user approved it; the approval is consumed in the same batch.</summary>
    Approval,
}
