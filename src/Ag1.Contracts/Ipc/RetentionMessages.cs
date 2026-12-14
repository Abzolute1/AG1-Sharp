using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// The journal's retention (audit 2026-12-02, J6): a setting whose default keeps everything, and a dry run that says what it would
/// remove. Only a closed session that is neither pinned nor running a turn, and whose last event is older than the setting, is ever
/// a candidate. This build removes nothing: the answer is the plan alone.
/// </summary>
public static class RetentionMethods
{
    /// <summary>The retention plan; with <c>set: true</c>, from an owner only, the setting is changed first.</summary>
    public const string Plan = "journal.retention";
}

/// <summary><c>journal.retention</c>'s request.</summary>
/// <param name="Set">True to change the setting to <paramref name="KeepDays"/> first (owner only).</param>
/// <param name="KeepDays">With <paramref name="Set"/>: keep sessions this many days after their last event, 1 to 36,500; absent to keep everything.</param>
public sealed record RetentionBody(bool? Set = null, int? KeepDays = null);

/// <summary>The answer to <c>journal.retention</c>.</summary>
/// <param name="WouldGo">The sessions retention would cover now, oldest first.</param>
/// <param name="KeptPinned">How many closed sessions old enough are kept because they are pinned.</param>
/// <param name="KeptBusy">How many are kept because a turn of theirs runs.</param>
/// <param name="Note">What the plan means, for a person to read.</param>
/// <param name="KeepDays">The setting: days a closed session is kept after its last event; absent when everything is kept, the default.</param>
public sealed record RetentionPlanBody(IReadOnlyList<RetentionSessionBody> WouldGo, int KeptPinned, int KeptBusy, string Note, int? KeepDays = null);

/// <summary>One session a retention plan would cover.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Title">Its title, as the list shows it; absent with none.</param>
/// <param name="LastActivityUtc">When its last event happened.</param>
/// <param name="Deleted">True when the owner deleted it; absent otherwise.</param>
public sealed record RetentionSessionBody(SessionId SessionId, string? Title = null, DateTimeOffset? LastActivityUtc = null, bool? Deleted = null);
