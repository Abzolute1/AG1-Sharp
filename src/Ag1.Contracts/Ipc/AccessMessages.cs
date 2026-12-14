using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// The access level of a session (2026-12-03). The default is the policy's mode, read and set with <c>policy.get</c> and
/// <c>policy.set{mode}</c>; a session's own level is set at <c>session.create{mode}</c> and changed with
/// <see cref="SessionModeSet"/>; <c>session.list</c> names it, and the journal event <c>session.mode_changed</c> reaches every
/// subscriber when it changes.
/// </summary>
public static class AccessMethods
{
    /// <summary>
    /// Changes a session's own access level; it counts from the session's next action. A level looser than the policy's asks
    /// the owner once, in the approval sheet, and is refused to an automation connection; a stricter one asks nothing.
    /// </summary>
    public const string SessionModeSet = "session.mode.set";
}

/// <summary><c>session.mode.set</c>: answered with the session's <see cref="SessionInfoBody"/>.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Mode"><c>standard</c>, <c>full-access</c> or <c>locked-down</c>, or an older name; absent to follow the policy's again.</param>
public sealed record SessionModeSetBody(SessionId SessionId, string? Mode = null);
