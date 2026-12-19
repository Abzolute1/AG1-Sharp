using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;
using Ag1.Journal;
using Ag1.Journal.Rows;

namespace Ag1.Host.Providers;

/// <summary>
/// <c>model.list</c>, <c>model.set</c>, <c>model.add</c> and <c>model.remove</c> (audit 2026-12-02, P1). The list is open to any
/// connection; the three that change something are owner only, which the router checks before they are called. A session's choice
/// takes effect at its next turn; no running turn changes its model.
/// </summary>
/// <param name="models">The models of the Host's sessions.</param>
/// <param name="reader">The journal, which says which sessions there are.</param>
internal sealed class ModelMethods(SessionModels models, JournalReader reader)
{
    /// <summary>The profiles and the one in use for the session the request names, or for new sessions.</summary>
    public async Task<ModelListBody> ListAsync(ModelListRequestBody request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.SessionId is { } session)
        {
            await RequireSessionAsync(session, cancellationToken).ConfigureAwait(false);
        }

        await models.RefreshAsync(cancellationToken).ConfigureAwait(false);
        (ProviderProfile? inUse, ModelEffort effort) = models.Catalog.For(request.SessionId);
        string? served = null;
        if (inUse is { SelfHosted: true })
        {
            (inUse, served) = await models.ServedAsync(inUse, cancellationToken).ConfigureAwait(false);
        }

        ModelListBody list = ModelList.Of(models.Catalog.View(), inUse, effort, request.SessionId, served, models.Catalog.Directory?.Store.Shown());
        return inUse is null && request.SessionId is { } id && models.Catalog.HasChoice(id)
            ? list with { Problem = "This chat's model is unavailable or its destination changed. Restore it or choose a model to continue." }
            : list;
    }

    /// <summary>The owner's on/off of a model in the picker (provider setup of 2026-12-03).</summary>
    /// <exception cref="Ag1Exception">No model of that id is known.</exception>
    public Task<ModelListBody> ShowAsync(ModelShowBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ProviderDirectory directory = models.Catalog.Directory ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host was composed without providers.");
        bool known = models.Catalog.View().Find(body.Id) is not null || directory.Snapshot().Models.Any(model => string.Equals(model.Id, body.Id, StringComparison.Ordinal));
        if (!known)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"There is no model '{body.Id}'.");
        }

        directory.Store.Show(body.Id, body.Shown);
        directory.Changed();
        return ListAsync(new ModelListRequestBody(), cancellationToken);
    }

    /// <summary>The owner's choice of a session's model, or of the default of new sessions, and its effort.</summary>
    /// <exception cref="Ag1Exception">The session, the profile or the effort is not one there is, or the store cannot be written.</exception>
    public async Task<ModelListBody> SetAsync(ModelSetBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body.SessionId is { } session)
        {
            await RequireSessionAsync(session, cancellationToken).ConfigureAwait(false);
        }
        else if (body.Effort is not null)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, "An effort is chosen for a session; a profile's own effort is set with model.add.");
        }

        models.Catalog.Choose(body.SessionId, body.Profile, body.Effort);
        return await ListAsync(new ModelListRequestBody(body.SessionId), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The owner's profile, checked, in the store.</summary>
    /// <exception cref="Ag1Exception">The profile is not valid, or the store cannot be read or written.</exception>
    public Task<ModelListBody> AddAsync(ModelAddBody body, CancellationToken cancellationToken)
    {
        models.Catalog.Put(ProfileCodec.ToProfile(body), body.MakeDefault);
        return ListAsync(new ModelListRequestBody(), cancellationToken);
    }

    /// <summary>The owner's profile, out of the store.</summary>
    /// <exception cref="Ag1Exception">The store has no such profile, or cannot be read or written.</exception>
    public Task<ModelListBody> RemoveAsync(ModelRemoveBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        models.Catalog.Remove(body.Id);
        return ListAsync(new ModelListRequestBody(), cancellationToken);
    }

    /// <summary>A session the journal holds, and has not closed.</summary>
    private async Task RequireSessionAsync(SessionId session, CancellationToken cancellationToken)
    {
        IReadOnlyList<SessionRow> sessions = await reader.ListSessionsAsync(cancellationToken).ConfigureAwait(false);
        if (sessions.FirstOrDefault(row => row.SessionId == session) is not { } found)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {session} does not exist.");
        }

        if (found.State == Domain.StateMachines.SessionState.Closed)
        {
            throw new Ag1Exception(ErrorCodes.SessionNotActive, $"Session {session} is closed; its model no longer changes.");
        }
    }
}
