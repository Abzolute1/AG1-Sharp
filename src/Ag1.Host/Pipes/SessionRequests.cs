using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Events;
using Ag1.Host.Sessions;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Turns;

namespace Ag1.Host.Pipes;

/// <summary>
/// The methods of a session's life that a client sends beside its creation: its turns, which outlive the client that sent them
/// (audit 2026-12-02, P7), the list, and the owner's labels: rename, pin, archive and delete (desktop of 2026-12-03). A deleted
/// session takes no more turns and is never listed again.
/// </summary>
internal sealed class SessionRequests
{
    private const string DeleteNote =
        "The conversation is closed and removed from every list. The journal keeps the record of what it did, as it keeps every event; "
        + "the files it stored are removed only by the journal's retention setting, which keeps everything unless you change it.";

    private readonly SessionDirectory _sessions;
    private readonly SessionFacts _facts;
    private readonly EventHub _hub;
    private readonly SessionLabels _labels;
    private readonly RetentionPlanner _retention;
    private readonly Domain.Ports.IWorkspaceGrantStore? _grants;

    public SessionRequests(SessionDirectory sessions, SessionFacts facts, EventHub hub, SessionLabels labels, RetentionPlanner retention, Domain.Ports.IWorkspaceGrantStore? grants = null)
    {
        _retention = retention;
        _grants = grants;
        _sessions = sessions;
        _facts = facts;
        _hub = hub;
        _labels = labels;
    }

    /// <summary>The methods this class answers.</summary>
    public static bool Handles(string method) => method is UiMethods.SessionList or UiMethods.PromptSend or UiMethods.GoalStart or UiMethods.TurnStop or UiMethods.TurnSteer
        or SessionMethods.Rename or SessionMethods.Pin or SessionMethods.Archive or SessionMethods.Delete or RetentionMethods.Plan;

    /// <summary>A session's agents settings for <c>session.list</c> (parallel subagents of 2026-12-03); none for a Host without them.</summary>
    public Func<SessionId?, SessionSettingsBody>? Agents { get; set; }

    /// <summary>The files attached to prompts (2026-12-03); none for a Host composed without them, which refuses an attachment.</summary>
    public PromptFiles? Files { get; set; }

    /// <summary>Checks a reference against the latest completed reply inside the session's turn slot.</summary>
    public Images.ChatImageEdit? ImageEdits { get; init; }

    /// <summary>The owner's labels, for the methods that refuse a deleted session.</summary>
    public SessionLabels Labels => _labels;

    /// <summary>Answers one of the methods of <see cref="Handles"/>.</summary>
    public async Task<JsonElement> DispatchAsync(ClientConnection from, string method, Envelope request, CancellationToken cancellationToken)
    {
        switch (method)
        {
            case UiMethods.SessionList:
                // Every session in one read of the journal (audit 2026-12-02, J7), with the owner's labels.
                SessionListRequestBody asked = IpcBody.Decode<SessionListRequestBody>(request.Body);
                IReadOnlyDictionary<WorkspaceId, string>? folders = _grants is null ? null
                    : (await _grants.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(static grant => grant.WorkspaceId, static grant => grant.RootPath);
                // What waits for the owner only to a client that asks for it (2026-12-11): any other is answered as before.
                var view = new SessionListView(_sessions.Owners.IsAsking, _sessions.Turns.IsRunning, _labels.Of, asked.IncludeArchived == true, Agents: Agents, Folders: folders, Asked: asked.Waiting == true ? _sessions.Owners.Asked : null);
                return IpcBody.Encode(new SessionListBody(await _facts.ListAsync(view, cancellationToken).ConfigureAwait(false)));
            case UiMethods.PromptSend:
                PromptSendBody prompt = IpcBody.Decode<PromptSendBody>(request.Body);
                RequireNotDeleted(prompt.SessionId);
                PromptSendBody original = prompt;
                prompt = prompt with { Prompt = Skills.SkillPrompts.Place(_sessions.Models?.Skills, from.IsOwner, prompt.Prompt, prompt.SessionId) };
                (string text, Contracts.Model.ImagePart? attached) = prompt.Attachments is not { Count: > 0 } ? (prompt.Prompt, null)
                    : Files is { } files ? await files.PrepareAsync(from.IsOwner, prompt.SessionId, prompt.Prompt, prompt.Attachments, cancellationToken).ConfigureAwait(false)
                    : throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host takes no attached files.");
                Contracts.Model.ImageTool? images = Images.ChatImageTool.ForMessage(from.IsOwner, original, attached);
                // A reply of an offer is the owner's own press: from any other connection, or with files, the message is the sender's words.
                OfferPick? pick = from.IsOwner && prompt.Offer is { } offer && prompt.Attachments is not { Count: > 0 } ? new OfferPick(offer.TurnId, offer.Choice) : null;
                return IpcBody.Encode(await TurnAsync(from, prompt.SessionId, (actor, stop) => images is null && (!from.IsOwner || attached is null)
                    ? actor.PromptAsync(text, pick, stop) : PromptWithImagesAsync(actor, prompt.SessionId, text, images, attached, stop), cancellationToken).ConfigureAwait(false));
            case UiMethods.GoalStart:
                // A goal starts as a turn of its session, attended as a prompt is (plan revision 43, G2).
                GoalStartBody goal = IpcBody.Decode<GoalStartBody>(request.Body);
                // The owner's /name at the start of the objective starts the skill as a prompt's does (2026-12-11): its block goes to the model
                // once, in the goal's opening message, and the objective the goal keeps is the owner's words. A block of the objective's own is refused.
                string? invoked = Skills.SkillPrompts.Invoked(_sessions.Models?.Skills, from.IsOwner, goal.Objective, goal.SessionId);
                // Budgets the client chose pass through as given, a member left out with no limit; none at all takes the default rule for
                // the session's model, and no limit on a priced model is the owner's (row D-P8-115). The spec refuses a limit below 1.
                GoalBudgets? budgets = goal.Budgets is { } chosen ? GoalDecisions.LimitsOf(chosen) : null;
                var spec = new GoalSpec(
                    goal.Objective,
                    goal.Criteria ?? [],
                    ModeOf(goal.Mode),
                    goal.AllowTestChanges,
                    budgets,
                    goal.Requirements?.Select(static requirement => new GoalRequirement(requirement.Id, requirement.Text, requirement.VerifierId)).ToArray(),
                    goal.Rigorous == true,
                    goal.Specs,
                    goal.PlanByRule == true,
                    goal.NoPlanOffer == true)
                { Invoked = invoked };
                return IpcBody.Encode(await TurnAsync(from, goal.SessionId, (actor, stop) => actor.StartGoalAsync(spec, from.IsOwner, stop), cancellationToken).ConfigureAwait(false));
            case UiMethods.TurnSteer:
                TurnSteerBody update = IpcBody.Decode<TurnSteerBody>(request.Body);
                RequireNotDeleted(update.SessionId);
                return IpcBody.Encode(new TurnSteerResultBody(await _sessions.SteerAsync(update.SessionId, update.TurnId, update.Text, cancellationToken).ConfigureAwait(false)));
            case UiMethods.TurnStop:
                return IpcBody.Encode(new TurnStopResultBody(_sessions.StopTurn(IpcBody.Decode<SessionRefBody>(request.Body).SessionId)));
            case RetentionMethods.Plan:
                return IpcBody.Encode(await RetentionAsync(from, IpcBody.Decode<RetentionBody>(request.Body), cancellationToken).ConfigureAwait(false));
            case SessionMethods.Delete:
                return IpcBody.Encode(await DeleteAsync(IpcBody.Decode<SessionRefBody>(request.Body).SessionId, cancellationToken).ConfigureAwait(false));
            default:
                return await LabelAsync(method, request, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Refuses a session that was deleted: it takes nothing more.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.EntityNotFound"/>: it was deleted.</exception>
    public void RequireNotDeleted(SessionId sessionId)
    {
        if (_labels.IsDeleted(sessionId))
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {sessionId} was deleted. Start a new session to go on.");
        }
    }

    /// <summary>A goal's mode from its word on the wire; any other word is refused.</summary>
    private static GoalMode ModeOf(string mode) => mode switch
    {
        GoalModes.Direct => GoalMode.Direct,
        GoalModes.PlanFirst => GoalMode.PlanFirst,
        _ => throw new MalformedValueException(ErrorCodes.TextMalformed, $"A goal's mode is {GoalModes.Direct} or {GoalModes.PlanFirst}."),
    };

    /// <summary>
    /// <c>session.attend</c> (2026-12-10): the owner's connection attends the session and is shown its open questions; the session's actor,
    /// which may be running the turn a question waits in, is not asked anything.
    /// </summary>
    public async Task AttendAsync(ClientConnection from, SessionId sessionId, CancellationToken cancellationToken)
    {
        RequireNotDeleted(sessionId);
        (await _sessions.LoadAsync(sessionId, cancellationToken).ConfigureAwait(false)).Presenter.Attach(from);
    }

    private async Task<TurnResult> PromptWithImagesAsync(SessionActor actor, SessionId session, string text, Contracts.Model.ImageTool? images, Contracts.Model.ImagePart? attached, CancellationToken stop)
    {
        if (images?.Source is not null)
        {
            images = ImageEdits is { } edits
                ? await edits.CheckAsync(session, images, attached, stop).ConfigureAwait(false)
                : throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This chat cannot edit the last image.");
        }

        return await actor.PromptWithImagesAsync(text, images, stop, attached?.Digest).ConfigureAwait(false);
    }

    /// <summary>Reserve the chat before loading it, so a second image request cannot wait and then send.</summary>
    public Task<T> ImageAsync<T>(SessionId sessionId, Func<SessionActor, Task<T>> draw, CancellationToken cancellationToken)
    {
        RequireNotDeleted(sessionId);
        return _sessions.Turns.RunImageAsync(sessionId, async () =>
        {
            SessionEntry entry = await _sessions.ResumeAsync(sessionId, cancellationToken).ConfigureAwait(false);
            RequireNotDeleted(sessionId);
            _hub.OnSessionChanged(sessionId, deleted: false);
            return await draw(entry.Actor).ConfigureAwait(false);
        });
    }

    /// <summary>Runs a turn of the session for the client, which may leave while it runs (P7).</summary>
    private async Task<TurnResultBody> TurnAsync(ClientConnection from, SessionId sessionId, Func<Kernel.Sessions.SessionActor, CancellationToken, Task<TurnResult>> run, CancellationToken cancellationToken)
    {
        RequireNotDeleted(sessionId);
        // A message or a goal from the owner is the explicit request to go on (7.4): a session a restart left suspended is resumed
        // first, instead of refusing the owner their own chat. Another client still has to resume it by name.
        SessionEntry entry = from.IsOwner
            ? await _sessions.ResumeAsync(sessionId, cancellationToken).ConfigureAwait(false)
            : await _sessions.LoadAsync(sessionId, cancellationToken).ConfigureAwait(false);
        entry.Presenter.Attach(from);
        TurnResult result = await _sessions.Turns.RunAsync(from, sessionId, stop => run(entry.Actor, stop), cancellationToken).ConfigureAwait(false);
        return RequestRouter.ResultBody(result);
    }

    /// <summary>Rename, pin and archive: the owner's labels change, and every subscriber is told.</summary>
    private async Task<JsonElement> LabelAsync(string method, Envelope request, CancellationToken cancellationToken)
    {
        (SessionId sessionId, Func<SessionLabel, SessionLabel> change) = method switch
        {
            SessionMethods.Rename => Rename(IpcBody.Decode<SessionRenameBody>(request.Body)),
            SessionMethods.Pin => Pin(IpcBody.Decode<SessionPinBody>(request.Body)),
            _ => Archive(IpcBody.Decode<SessionArchiveBody>(request.Body)),
        };
        await RequireListedAsync(sessionId, cancellationToken).ConfigureAwait(false);
        Change(sessionId, change);
        _hub.OnSessionChanged(sessionId, deleted: false);
        return IpcBody.Encode(new EmptyBody());
    }

    /// <summary>A title of the owner's own, trimmed to one line; an empty one goes back to the title the first prompt gives.</summary>
    private static (SessionId, Func<SessionLabel, SessionLabel>) Rename(SessionRenameBody rename)
    {
        string title = string.Join(' ', (rename.Title ?? string.Empty).Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (title.Length > SessionLabels.MaxTitle || title.Any(char.IsControl))
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"A session's title is one line of at most {SessionLabels.MaxTitle} characters.");
        }

        return (rename.SessionId, label => label with { Title = title.Length == 0 ? null : title });
    }

    private static (SessionId, Func<SessionLabel, SessionLabel>) Pin(SessionPinBody pin) => (pin.SessionId, label => label with { Pinned = pin.Pinned });

    private static (SessionId, Func<SessionLabel, SessionLabel>) Archive(SessionArchiveBody archive) => (archive.SessionId, label => label with { Archived = archive.Archived });

    /// <summary>
    /// Deletes a session (owner only): refused while a turn runs, closed when it is open, then marked deleted and gone from every
    /// list. Nothing of the journal is removed here; the answer says what stays.
    /// </summary>
    private async Task<SessionDeleteResultBody> DeleteAsync(SessionId sessionId, CancellationToken cancellationToken)
    {
        SessionInfoBody listed = await RequireListedAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (_sessions.Turns.IsRunning(sessionId) || listed.Busy == true)
        {
            throw new Ag1Exception(ErrorCodes.SessionNotActive, $"Session {sessionId} is running a turn. Stop it first, then delete the session.");
        }

        bool close = !string.Equals(listed.State, "closed", StringComparison.Ordinal);
        if (close)
        {
            await _sessions.CloseAsync(sessionId, cancellationToken).ConfigureAwait(false);
        }

        DateTimeOffset now = _sessions.Time.GetUtcNow();
        Change(sessionId, label => label with { DeletedUtc = now, Pinned = false });
        _hub.OnSessionChanged(sessionId, deleted: true);
        return new SessionDeleteResultBody(sessionId, close, DeleteNote);
    }

    /// <summary>The retention plan (audit J6), after an owner's change of its setting when one was sent.</summary>
    private async Task<RetentionPlanBody> RetentionAsync(ClientConnection from, RetentionBody body, CancellationToken cancellationToken)
    {
        if (body.Set == true)
        {
            if (!from.IsOwner)
            {
                throw new Ag1Exception(ErrorCodes.RoleNotPermitted, "Only an owner connection changes how long the journal keeps sessions.");
            }

            try
            {
                _retention.Set(body.KeepDays);
            }
            catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
            {
                throw new Ag1Exception(ErrorCodes.HostDefect, $"The Host could not save the retention setting: {failed.Message} Nothing changed; try again.", failed);
            }
        }

        var view = new SessionListView(_sessions.Owners.IsAsking, _sessions.Turns.IsRunning, _labels.Of, IncludeArchived: true, IncludeDeleted: true);
        return await _retention.PlanAsync(_facts, view, _sessions.Time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The session as the full list shows it; refused when there is none, or it was deleted.</summary>
    private async Task<SessionInfoBody> RequireListedAsync(SessionId sessionId, CancellationToken cancellationToken)
    {
        RequireNotDeleted(sessionId);
        var view = new SessionListView(_sessions.Owners.IsAsking, _sessions.Turns.IsRunning, _labels.Of, IncludeArchived: true);
        return (await _facts.ListAsync(view, cancellationToken).ConfigureAwait(false)).FirstOrDefault(one => one.SessionId == sessionId)
            ?? throw new Ag1Exception(ErrorCodes.EntityNotFound, $"There is no session {sessionId}.");
    }

    private void Change(SessionId sessionId, Func<SessionLabel, SessionLabel> change)
    {
        try
        {
            _labels.Change(sessionId, change);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            throw new Ag1Exception(ErrorCodes.HostDefect, $"The Host could not save the change to session {sessionId}: {failed.Message} Nothing changed; try again.", failed);
        }
    }
}
