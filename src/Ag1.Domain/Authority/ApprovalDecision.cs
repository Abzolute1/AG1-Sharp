namespace Ag1.Domain.Authority;

/// <summary>What an approver answered.</summary>
public enum ApprovalDecision
{
    /// <summary>Never an answer; the value of an unset field. Treated as a denial.</summary>
    None = 0,

    /// <summary>The action may run once.</summary>
    Approve,

    /// <summary>The action may not run.</summary>
    Deny,
}
