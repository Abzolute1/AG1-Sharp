using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// The agents a session works with (parallel subagents of 2026-12-03): how many subagents may run at once, and whether its turns run
/// as Ultra orchestrations. <c>session.settings</c> reads them, for a session or for new sessions, and is open to any connection;
/// <c>session.settings.set</c> changes them and is owner only. Every change is sent to every subscriber as
/// <c>session.settings.changed</c> with the new <see cref="SessionSettingsBody"/>. A change takes effect at the session's next turn.
/// </summary>
public static class AgentMethods
{
    /// <summary>Reads the agents settings of a session, or of new sessions.</summary>
    public const string Read = "session.settings";

    /// <summary>Owner only: changes the agents limit of a session or of new sessions, or a session's Ultra switch.</summary>
    public const string Set = "session.settings.set";

    /// <summary>Event: a session's agents settings, or those of new sessions, changed; the body is the new <see cref="SessionSettingsBody"/>.</summary>
    public const string Changed = "session.settings.changed";

    /// <summary>Event: an Ultra turn moved on; the body is a <see cref="TurnUltraBody"/>. Not durable: the journal holds every child.</summary>
    public const string TurnUltra = "turn.ultra";

    /// <summary>The fewest agents a limit allows.</summary>
    public const int MinAgents = 1;

    /// <summary>The most agents a limit allows.</summary>
    public const int MaxAgents = 16;

    /// <summary>The agents limit of new sessions until the owner sets another.</summary>
    public const int DefaultAgents = 4;
}

/// <summary>The request of <c>session.settings</c>.</summary>
/// <param name="SessionId">The session; null for new sessions.</param>
public sealed record SessionSettingsReadBody(SessionId? SessionId = null);

/// <summary>The request of <c>session.settings.set</c>: each part that is given is changed; a part left out stays.</summary>
/// <param name="SessionId">The session; null for new sessions.</param>
/// <param name="Agents">The agents limit, 1 to 16: the session's own, or the default of new sessions.</param>
/// <param name="FollowDefault">With a session: drop its own limit, so that it follows the default of new sessions again.</param>
/// <param name="Ultra">
/// With a session: whether its turns run as Ultra orchestrations, turned on only where it is offered. Without one (2026-12-03): whether
/// new sessions whose model offers Ultra start with it on; sessions that exist keep their own switch.
/// </param>
/// <param name="Levels">
/// Without a session only (2026-12-03): the reasoning level new sessions of a model start at, by the model's profile id (as
/// <c>model.list</c> names it), one of that model's levels; a null level drops it, so that new sessions of the model take the model's
/// own. A model left out stays as it is. A session created without a level of its own takes it; sessions that exist keep theirs.
/// </param>
/// <param name="Instructions">
/// Without a session only (project instructions of 2026-12-10): whether sessions give the model the project's standing instructions, the
/// <c>AGENTS.md</c> or else <c>CLAUDE.md</c> in their folder's root. On until the owner turns it off; it applies to every session from
/// its next turn.
/// </param>
/// <param name="PlanOffer">
/// Without a session only (plan first, 2026-12-11): whether the owner's start of a large goal that is not plan first is answered with the
/// harness's offer to plan it first, a decision card. On until the owner turns it off; it applies to the next goal started.
/// </param>
/// <param name="OwnerMemory">
/// Without a session only (owner memory of 2026-12-12): whether every session gives the model the entries kept about the owner, in
/// <c>&lt;owner_preferences&gt;</c>. On until the owner turns it off; it applies to every session from its next turn, and while it is off a
/// model's write about the owner is refused. The entries are kept either way.
/// </param>
/// <param name="FolderMemory">
/// Without a session only (owner memory of 2026-12-12): whether sessions give the model what is kept about their folder, in
/// <c>&lt;memory&gt;</c>. On until the owner turns it off; it applies from each session's next turn, and while it is off a model's write
/// about a folder is refused.
/// </param>
/// <param name="ApprovalCards">
/// Without a session only (the owner's decision of 2026-12-13): <c>small</c>, one line with the details a click away, approved from there,
/// or <c>full</c>, everything on the card before the owner can approve. Small until the owner chooses Full; it applies to the next question.
/// </param>
public sealed record SessionSettingsSetBody(SessionId? SessionId = null, int? Agents = null, bool? FollowDefault = null, bool? Ultra = null, IReadOnlyDictionary<string, string?>? Levels = null, bool? Instructions = null, bool? PlanOffer = null, bool? OwnerMemory = null, bool? FolderMemory = null, string? ApprovalCards = null);

/// <summary>The agents settings of a session or of new sessions, as in force now.</summary>
/// <param name="Agents">The agents limit in force: the session's own, else the default; 1 for a model that runs on this PC or the owner's network.</param>
/// <param name="DefaultAgents">The default limit of new sessions.</param>
/// <param name="SessionId">The session the answer is about; absent for new sessions.</param>
/// <param name="OwnAgents">The session's own limit; absent when it follows the default.</param>
/// <param name="Running">How many subagents of the session run now; absent for new sessions.</param>
/// <param name="Ultra">True when the session's turns run as Ultra orchestrations; absent when they do not.</param>
/// <param name="UltraOffered">True when the session's model offers Ultra; absent when it does not, and the switch is then not shown.</param>
/// <param name="DefaultUltra">For new sessions (2026-12-03): true when new sessions whose model offers Ultra start with it on; absent when off.</param>
/// <param name="Levels">
/// For new sessions (2026-12-03): the reasoning level new sessions of each model start at, by the model's profile id, for the models
/// the owner set one for; absent when none is set. A model not in it starts at its own default level.
/// </param>
/// <param name="Instructions">
/// For new sessions (2026-12-10): whether sessions give the model the project's standing instructions from their folder; false when the
/// owner turned it off, absent while it is on.
/// </param>
/// <param name="PlanOffer">
/// For new sessions (2026-12-11): whether a large goal started without plan first is answered with the harness's offer to plan it first;
/// false when the owner turned it off, absent while it is on.
/// </param>
/// <param name="OwnerMemory">For new sessions (2026-12-12): false when the owner turned memories about them off; absent while on.</param>
/// <param name="FolderMemory">For new sessions (2026-12-12): false when the owner turned notes about folders off; absent while on.</param>
/// <param name="ApprovalCards">For new sessions (2026-12-13): <c>full</c> when the owner chose full approval cards; absent for small.</param>
public sealed record SessionSettingsBody(int Agents, int DefaultAgents, SessionId? SessionId = null, int? OwnAgents = null, int? Running = null, bool? Ultra = null, bool? UltraOffered = null, bool? DefaultUltra = null, IReadOnlyDictionary<string, string>? Levels = null, bool? Instructions = null, bool? PlanOffer = null, bool? OwnerMemory = null, bool? FolderMemory = null, string? ApprovalCards = null);

/// <summary>The words of the owner's "Approval cards" (2026-12-13), as <see cref="SessionSettingsSetBody.ApprovalCards"/> spells them.</summary>
public static class ApprovalCards
{
    /// <summary>One line, the details a click away, approved from there: the default.</summary>
    public const string Small = "small";

    /// <summary>Everything on the card before the owner can approve.</summary>
    public const string Full = "full";

    /// <summary>Whether <paramref name="cards"/> is one of the two.</summary>
    public static bool IsKnown(string? cards) => string.Equals(cards, Small, StringComparison.Ordinal) || string.Equals(cards, Full, StringComparison.Ordinal);
}

/// <summary>The event <c>turn.ultra</c>: where an Ultra turn stands, in one line for a person.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="TurnId">The turn.</param>
/// <param name="Phase">One of <c>scout</c>, <c>plan</c>, <c>build</c>, <c>verify</c> and <c>integrate</c>, in that order.</param>
/// <param name="Text">What happens now, in plain words.</param>
/// <param name="Agents">About how many subagents the turn uses in all, as now estimated.</param>
/// <param name="Limit">How many run at once at most.</param>
/// <param name="Item">The work item the line is about, from 1; absent when it is about the turn.</param>
/// <param name="Verified">The work items verified so far.</param>
/// <param name="Items">The work items of the plan so far.</param>
public sealed record TurnUltraBody(SessionId SessionId, TurnId TurnId, string Phase, string Text, int Agents, int Limit, int? Item = null, int Verified = 0, int Items = 0);
