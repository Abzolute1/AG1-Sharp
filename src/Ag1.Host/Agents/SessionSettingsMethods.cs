using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Host.Events;
using Ag1.Host.Providers;
using Ag1.Host.Sessions;
using Ag1.Journal;
using Ag1.Journal.Rows;

namespace Ag1.Host.Agents;

/// <summary>
/// <c>session.settings</c> and <c>session.settings.set</c> (parallel subagents of 2026-12-03): the agents limit of a session or of new
/// sessions, a session's Ultra switch, and whether sessions load the project's instructions (2026-12-10). The read is open to any connection; the change is owner only, which the router checks
/// before it is called, and is told to every subscriber as <c>session.settings.changed</c>. A change takes effect at the session's
/// next turn; a turn that runs keeps what it started with.
/// </summary>
internal sealed class SessionSettingsMethods(SessionModels models, AgentSettings settings, SessionDirectory sessions, JournalReader reader, EventHub hub)
{
    /// <summary>The settings of the session the request names, or of new sessions.</summary>
    public async Task<SessionSettingsBody> ReadAsync(SessionSettingsReadBody request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.SessionId is { } session)
        {
            await RequireSessionAsync(session, cancellationToken).ConfigureAwait(false);
        }

        return Describe(request.SessionId);
    }

    /// <summary>Changes what the request gives, and tells every subscriber.</summary>
    /// <exception cref="Ag1Exception">The session is not one there is, the limit is out of bounds, or Ultra is not offered for its model.</exception>
    public async Task<SessionSettingsBody> SetAsync(SessionSettingsSetBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body.SessionId is not { } session)
        {
            if (body.FollowDefault is not null)
            {
                throw new MalformedValueException(ErrorCodes.TextMalformed, "Following the default is chosen for a session; new sessions have the default itself.");
            }

            if (body.Agents is null && body.Ultra is null && body.Levels is null && body.Instructions is null && body.PlanOffer is null && body.OwnerMemory is null && body.FolderMemory is null && body.ApprovalCards is null)
            {
                throw new MalformedValueException(ErrorCodes.TextMalformed, "Give what new sessions start with: the agents limit (1 to 16), Ultra on or off, a model's reasoning level, the project's instructions on or off, the offer to plan a large goal first on or off, memories on or off, or approval cards small or full.");
            }

            SetDefaults(body);
        }
        else
        {
            if (body.Levels is not null)
            {
                throw new MalformedValueException(ErrorCodes.TextMalformed, "A session's reasoning level is chosen with model.set; levels here are those new sessions start at.");
            }

            if (body.Instructions is not null || body.PlanOffer is not null || body.OwnerMemory is not null || body.FolderMemory is not null || body.ApprovalCards is not null)
            {
                throw new MalformedValueException(ErrorCodes.TextMalformed, "The project's instructions, the offer to plan a large goal first, memories and approval cards are turned on or off for every session at once; give no session.");
            }

            await RequireSessionAsync(session, cancellationToken).ConfigureAwait(false);
            if (body.Ultra == true && !UltraOffer.Offered(models.Catalog, session))
            {
                throw new Ag1Exception(ErrorCodes.PreconditionViolated, Unoffered(session));
            }

            settings.SetSession(session, body.Agents, body.FollowDefault == true, body.Ultra);
        }

        SessionSettingsBody now = Describe(body.SessionId);
        hub.SettingsChanged(now);
        return now;
    }

    /// <summary>
    /// Changes what new sessions start with: every level is checked before anything is written, so that a refused request changes
    /// nothing of the levels; the agents limit is checked before it is written as well.
    /// </summary>
    private void SetDefaults(SessionSettingsSetBody body)
    {
        foreach ((string profile, string? level) in body.Levels ?? new Dictionary<string, string?>(StringComparer.Ordinal))
        {
            models.Catalog.CheckDefaultLevel(profile, level);
        }

        if (body.Agents is { } agents)
        {
            settings.SetDefault(agents);
        }

        foreach ((string profile, string? level) in body.Levels ?? new Dictionary<string, string?>(StringComparer.Ordinal))
        {
            models.Catalog.SetDefaultLevel(profile, level);
        }

        if (body.Ultra is { } ultra)
        {
            settings.SetDefaultUltra(ultra);
        }

        if (body.Instructions is { } instructions)
        {
            settings.SetInstructions(instructions);
        }

        if (body.PlanOffer is { } planOffer)
        {
            settings.SetPlanOffer(planOffer);
        }

        if (body.OwnerMemory is not null || body.FolderMemory is not null)
        {
            settings.SetMemory(body.OwnerMemory, body.FolderMemory);
        }

        if (body.ApprovalCards is { } cards)
        {
            settings.SetApprovalCards(cards);
        }
    }

    /// <summary>The settings of a session, or of new sessions, as in force now.</summary>
    public SessionSettingsBody Describe(SessionId? session)
    {
        int fallback = settings.Default;
        if (session is not { } id)
        {
            IReadOnlyDictionary<string, string> levels = models.Catalog.DefaultLevels();
            return new SessionSettingsBody(fallback, fallback, DefaultUltra: settings.DefaultUltra ? true : null, Levels: levels.Count == 0 ? null : levels, Instructions: settings.Instructions ? null : false, PlanOffer: settings.PlanOffer ? null : false, OwnerMemory: settings.OwnerMemory ? null : false, FolderMemory: settings.FolderMemory ? null : false, ApprovalCards: settings.SmallApprovals ? null : ApprovalCards.Full);
        }

        (int? own, bool ultra) = settings.Of(id);
        bool selfHosted = models.Catalog.For(id).Profile is { SelfHosted: true };
        bool offered = UltraOffer.Offered(models.Catalog, id);
        return new SessionSettingsBody(selfHosted ? 1 : own ?? fallback, fallback, id, own, sessions.ChildrenRunning(id), ultra && offered ? true : null, offered ? true : null);
    }

    /// <summary>Why Ultra cannot be turned on for the session, in words a person reads.</summary>
    private string Unoffered(SessionId session) => models.Catalog.For(session).Profile switch
    {
        null => "This session has no model yet. Choose a model first.",
        { SelfHosted: true } => "Ultra runs several cloud agents at once, so it is not offered for a model that runs on your own computer or network.",
        _ => "Ultra is not offered for this session's model: it needs a cloud model that uses tools and has the extra high reasoning level.",
    };

    /// <summary>A session the journal holds, and has not closed.</summary>
    private async Task RequireSessionAsync(SessionId session, CancellationToken cancellationToken)
    {
        IReadOnlyList<SessionRow> rows = await reader.ListSessionsAsync(cancellationToken).ConfigureAwait(false);
        if (rows.FirstOrDefault(row => row.SessionId == session) is not { } found)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {session} does not exist.");
        }

        if (found.State == SessionState.Closed)
        {
            throw new Ag1Exception(ErrorCodes.SessionNotActive, $"Session {session} is closed; its settings no longer change.");
        }
    }
}
