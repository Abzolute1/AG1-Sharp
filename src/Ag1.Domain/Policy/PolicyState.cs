namespace Ag1.Domain.Policy;

/// <summary>Everything about the session and the policy that a decision depends on.</summary>
/// <param name="Mode">The session's mode: its access level.</param>
/// <param name="Tainted">Whether the session has taken in content from outside the workspace (SI-07).</param>
/// <param name="PresenterAttached">Whether somebody is there to answer a question.</param>
/// <param name="OnlyVerificationRemains">Whether the budget ledger reserves what is left for verification.</param>
/// <param name="Rules">The user's rules.</param>
/// <param name="FullRightsAllowed">
/// Whether the user answered a full-rights question with "for this session" (2026-12-03): in Standard, a command the sandbox
/// could not run then runs again with the user's rights without asking.
/// </param>
public sealed record PolicyState(
    SessionMode Mode,
    bool Tainted,
    bool PresenterAttached,
    bool OnlyVerificationRemains,
    IReadOnlyList<PolicyRule> Rules,
    bool FullRightsAllowed = false);
