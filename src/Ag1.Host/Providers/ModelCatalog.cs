using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;

namespace Ag1.Host.Providers;

/// <summary>
/// Which models the Host knows and which one each session talks to (audit 2026-12-02, P1). The profiles are the ones this build
/// ships, the owner's from <c>providers.json</c> (one of a built-in id in its place), and in a test the one it was composed with.
/// A session keeps the model it was first given until the owner switches it; a session with none takes the default of new
/// sessions, which <c>AG1S_PROVIDER</c> (or a test's composition) fixes for a run of the Host, and the owner's store gives
/// otherwise. Every change is the owner's, through an owner-only method; nothing a model or a tool returns reaches here.
/// </summary>
internal sealed class ModelCatalog
{
    private readonly Lock _gate = new();
    private readonly ModelStore _store;
    private readonly ProviderProfile? _composed;
    private readonly string? _fixed;
    private ProviderDirectory? _directory;
    private Func<LocalModels.LocalStartable?>? _local;

    /// <summary>
    /// A catalog over <paramref name="store"/>, with <paramref name="composed"/> as a test gives it, the default <paramref name="fixedId"/>
    /// names, and the providers <paramref name="directory"/> knows (provider setup of 2026-12-03).
    /// </summary>
    /// <exception cref="Ag1Exception">With <c>AG1-PRV-007</c>: <paramref name="fixedId"/> (<c>AG1S_PROVIDER</c>) names no profile there is.</exception>
    public ModelCatalog(ModelStore store, ProviderProfile? composed = null, string? fixedId = null, ProviderDirectory? directory = null)
    {
        _store = store;
        _composed = composed;
        _directory = directory;
        ProviderProfile? named = composed ?? HostProvider.Choose(fixedId, [.. View().Profiles.Select(static entry => entry.Profile)]);
        _fixed = named?.Id;
    }

    /// <summary>The providers the Host can reach; null for a catalog composed without them.</summary>
    public ProviderDirectory? Directory => Volatile.Read(ref _directory);

    /// <summary>Gives the catalog its directory, once, when the Host has the egress the directory checks keys through.</summary>
    /// <exception cref="InvalidOperationException">It has one already.</exception>
    public void Attach(ProviderDirectory directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        if (Interlocked.CompareExchange(ref _directory, directory, null) is not null)
        {
            throw new InvalidOperationException("The catalog has its directory already.");
        }
    }

    /// <summary>
    /// Gives the catalog the library's model the local server would start (2026-12-03): the built-in local profile is available with it
    /// while no server answers.
    /// </summary>
    public void AttachLocal(Func<LocalModels.LocalStartable?> startable) => Volatile.Write(ref _local, startable);

    /// <summary>
    /// Everything the catalog holds now: a test's composed profile, the built-in profiles (the owner's of the same id in their place, the
    /// rest with the catalog's reasoning), the owner's own, then a profile for each model a connected provider lists or a server on this
    /// PC serves that none of those reaches (provider setup of 2026-12-03).
    /// </summary>
    public CatalogView View()
    {
        lock (_gate)
        {
            (IReadOnlyList<ProviderProfile> owned, string? storedDefault, string? problem) = _store.Profiles();
            DirectorySnapshot directory = Directory?.Snapshot() ?? DirectorySnapshot.Empty;
            var entries = new List<CatalogEntry>();
            if (_composed is not null && !HostProvider.BuiltIn.Any(builtIn => Same(builtIn, _composed)))
            {
                entries.Add(new CatalogEntry(_composed, BuiltIn: false));
            }

            foreach (ProviderProfile builtIn in HostProvider.BuiltIn)
            {
                ProviderProfile? replacement = _composed is not null && Same(_composed, builtIn) ? _composed : owned.FirstOrDefault(own => Same(own, builtIn));
                entries.Add(replacement is null ? new CatalogEntry(Wired(builtIn, directory), BuiltIn: true) : new CatalogEntry(replacement, BuiltIn: false));
            }

            entries.AddRange(owned.Where(own => !entries.Exists(entry => Same(entry.Profile, own))).Select(static own => new CatalogEntry(own, BuiltIn: false)));
            entries.AddRange(directory.Models
                .Where(model => model is { Available: true, Profile: not null } && !entries.Exists(entry => Same(entry.Profile, model.Profile) || Reaches(entry.Profile, model.Profile)))
                .Select(static model => new CatalogEntry(model.Profile!, BuiltIn: false, Discovered: true)));
            LocalModels.LocalStartable? startable = Volatile.Read(ref _local)?.Invoke();
            Dictionary<string, EntryFacts> facts = entries.ToDictionary(static entry => entry.Profile.Id, entry => FactsOf(entry, directory, startable), StringComparer.Ordinal);
            string? defaultId = _fixed
                ?? (storedDefault is not null && entries.Exists(entry => string.Equals(entry.Profile.Id, storedDefault, StringComparison.Ordinal)) ? storedDefault : null)
                ?? Suggested(entries, facts, directory);
            return new CatalogView(entries, defaultId, _fixed is not null, problem, facts, directory);
        }
    }

    /// <summary>
    /// The default rule (provider setup of 2026-12-03) when the owner chose none, over the models a saved key or a server found on this
    /// PC makes available (the owner's own profiles become the default only when the owner says so): the only one; else the first of
    /// <see cref="DirectorySnapshot.Preferred"/> (each connected provider's preferred model in the catalog's order, then the servers found
    /// on this PC); else the first available; else none.
    /// </summary>
    private static string? Suggested(List<CatalogEntry> entries, Dictionary<string, EntryFacts> facts, DirectorySnapshot directory)
    {
        List<CatalogEntry> available = entries.FindAll(entry => facts[entry.Profile.Id] is { Available: true, Wired: true });
        if (available.Count <= 1)
        {
            return available.Count == 1 ? available[0].Profile.Id : null;
        }

        foreach (DirectoryModel preferred in directory.Preferred())
        {
            if (preferred.Profile is { } profile && available.Find(entry => Same(entry.Profile, profile) || Reaches(entry.Profile, profile)) is { } entry)
            {
                return entry.Profile.Id;
            }
        }

        return available[0].Profile.Id;
    }

    /// <summary>
    /// A built-in profile with the reasoning its model has in the catalog, or none for a model the catalog does not know; and, where the
    /// server on this PC serves a Qwen 4, that model's output limit and ceiling (row D-P8-105).
    /// </summary>
    private static ProviderProfile Wired(ProviderProfile builtIn, DirectorySnapshot directory)
    {
        DirectoryModel? found = directory.Find(builtIn);
        ProviderProfile wired = builtIn with { Reasoning = found?.Facts.Wire ?? ReasoningWire.Silent };
        return builtIn.Local && found?.Profile is { OutputCeiling: { } ceiling } served ? wired with { MaxOutputTokens = served.MaxOutputTokens, OutputCeiling = ceiling } : wired;
    }

    /// <summary>Whether <paramref name="one"/> reaches the same model as <paramref name="other"/>: the same origin and model.</summary>
    private static bool Reaches(ProviderProfile one, ProviderProfile other) =>
        string.Equals(one.Origin, other.Origin, StringComparison.Ordinal) && string.Equals(one.Model, other.Model, StringComparison.Ordinal);

    private EntryFacts FactsOf(CatalogEntry entry, DirectorySnapshot directory, LocalModels.LocalStartable? startable)
    {
        DirectoryModel? model = directory.Find(entry.Profile);
        if (LocalEntries.IsStarted(entry.Profile))
        {
            // The server the desktop starts: the library's model counts before it runs, and is named as a person reads it.
            model = LocalEntries.Model(entry.Profile, model, startable);
        }

        if (entry.BuiltIn || entry.Discovered)
        {
            return new EntryFacts(model, model?.Available ?? false, Wired: true, LocalEntries.VariantOf(entry.Profile, startable, model));
        }

        // The owner's profile, or a test's: usable when it needs no key or the vault holds it.
        bool available = Directory is null || ReferenceEquals(entry.Profile, _composed) || entry.Profile.SecretRef is not { } secret || Directory.HasKey(secret);
        return new EntryFacts(model, available, Wired: false);
    }

    /// <summary>The profile <paramref name="id"/> names, or null.</summary>
    public ProviderProfile? Find(string id) => View().Find(id);

    /// <summary>
    /// Whether the model <paramref name="profile"/> reaches takes images (images of 2026-12-04): what the picker is told of it
    /// (<see cref="Contracts.Ipc.ModelInfoBody.Vision"/>); null when the Host does not know.
    /// </summary>
    public bool? VisionOf(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return View().FactsOf(profile.Id).Model?.Facts.Vision;
    }

    /// <summary>
    /// The profile and effort of <paramref name="session"/>, or of new sessions when it is null: its own choice when it names a profile
    /// there is, else the default. With <paramref name="pin"/>, a session that has no choice yet is given the default as its own, so that
    /// a later change of the default does not change its model.
    /// </summary>
    public (ProviderProfile? Profile, ModelEffort Effort) For(SessionId? session, bool pin = false)
    {
        lock (_gate)
        {
            CatalogView view = View();
            SessionChoice? choice = session is { } one && _store.Choices().TryGetValue(one.ToString(), out SessionChoice? own) ? own : null;
            ProviderProfile? profile = choice is not null ? view.Find(choice.Profile) : null;
            if (profile is null && view.Default is { } defaultId)
            {
                profile = view.Find(defaultId);
                choice = null;
                if (pin && session is { } unpinned && profile is not null)
                {
                    // The level the owner gives new sessions of the model is the session's own from here on (2026-12-03).
                    choice = new SessionChoice(profile.Id, _store.Levels().GetValueOrDefault(profile.Id));
                    SessionChoice pinned = choice;
                    Persist(() => _store.WriteChoice(unpinned, pinned));
                }
            }

            return profile is null ? (null, ModelEffort.None) : (profile, EffortOf(choice?.Effort, _store.Levels().GetValueOrDefault(profile.Id), profile, view.FactsOf(profile.Id)));
        }
    }

    /// <summary>The sessions that have <paramref name="profileId"/> as their model now (2026-12-03); a closed session has none.</summary>
    public IReadOnlyList<SessionId> SessionsOf(string profileId)
    {
        lock (_gate)
        {
            return [.. _store.Choices().Where(pair => string.Equals(pair.Value.Profile, profileId, StringComparison.Ordinal)).Select(static pair => SessionId.Parse(pair.Key))];
        }
    }

    /// <summary>The reasoning level the owner gives new sessions of each model, by the profile's id (2026-12-03).</summary>
    public IReadOnlyDictionary<string, string> DefaultLevels()
    {
        lock (_gate)
        {
            return new Dictionary<string, string>(_store.Levels(), StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Sets, or with a null <paramref name="level"/> drops, the reasoning level new sessions of <paramref name="profileId"/> start at
    /// (2026-12-03): a session created without a level of its own takes it. Sessions that exist keep theirs.
    /// </summary>
    /// <exception cref="Ag1Exception">The profile is not one there is, the level not one of its model's, or the store cannot be written.</exception>
    public void SetDefaultLevel(string profileId, string? level)
    {
        lock (_gate)
        {
            CheckDefaultLevel(profileId, level);
            Persist(() => _store.WriteLevel(profileId, level), report: true);
        }
    }

    /// <summary>Refuses a profile there is not, and a level that is no effort word or one its model does not take; null is always taken.</summary>
    /// <exception cref="Ag1Exception">The profile is not one there is, or the level not one of its model's.</exception>
    public void CheckDefaultLevel(string profileId, string? level)
    {
        ArgumentNullException.ThrowIfNull(profileId);
        CatalogView view = View();
        if (view.Find(profileId) is null)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"There is no model profile '{profileId}'.");
        }

        if (level is null)
        {
            return;
        }

        if (!ModelEffortWords.TryParse(level, out _))
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"An effort is one of {string.Join(", ", ModelEffortWords.Every)}.");
        }

        if (view.FactsOf(profileId) is { Wired: true, Choosable: { } levels } && !levels.Contains(level, StringComparer.Ordinal))
        {
            throw new MalformedValueException(
                ErrorCodes.TextMalformed,
                levels.Count == 0 ? $"'{profileId}' has no reasoning level this build can send; it runs at its own default." : $"'{profileId}' takes the levels {string.Join(", ", levels)}.");
        }
    }

    /// <summary>
    /// The owner's choice (<c>model.set</c>): <paramref name="profileId"/> and <paramref name="effort"/> for <paramref name="session"/>,
    /// or as the default of new sessions when it is null. A null profile lets the session follow the default, or leaves new sessions
    /// without one.
    /// </summary>
    /// <exception cref="Ag1Exception">The profile is not one there is, the effort not a word there is, or the store cannot be written.</exception>
    public void Choose(SessionId? session, string? profileId, string? effort)
    {
        if (effort is not null && !ModelEffortWords.TryParse(effort, out _))
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"An effort is one of {string.Join(", ", ModelEffortWords.Every)}.");
        }

        lock (_gate)
        {
            CatalogView view = View();
            if (profileId is not null && view.Find(profileId) is null)
            {
                throw new Ag1Exception(ErrorCodes.EntityNotFound, $"There is no model profile '{profileId}'; there are {string.Join(", ", view.Profiles.Select(static entry => entry.Profile.Id))}.");
            }

            // A session's level is one of its model's (provider setup of 2026-12-03).
            string? target = profileId ?? (session is { } chosen ? For(chosen).Profile?.Id : null);
            if (effort is not null && target is not null && view.FactsOf(target).Choosable is { } levels && !levels.Contains(effort, StringComparer.Ordinal))
            {
                throw new MalformedValueException(
                    ErrorCodes.TextMalformed,
                    levels.Count == 0 ? $"'{target}' has no reasoning level this build can send; it runs at its own default." : $"'{target}' takes the levels {string.Join(", ", levels)}.");
            }

            if (session is { } one)
            {
                // A switch to a model of the catalog that names no level keeps the session's level when the new model has it; one it
                // lacks falls back, at the next turn, to the model's (EffortOf).
                string? kept = effort is null && profileId is not null && view.FactsOf(profileId).Wired && _store.Choices().TryGetValue(one.ToString(), out SessionChoice? had)
                    && had.Effort is { } old && view.FactsOf(profileId).Choosable.Contains(old, StringComparer.Ordinal) ? old : effort;
                Persist(() => _store.WriteChoice(one, profileId is null ? null : new SessionChoice(profileId, kept)), report: true);
                return;
            }

            (IReadOnlyList<ProviderProfile> owned, _, _) = _store.Profiles();
            Persist(() => _store.WriteProfiles(owned, profileId), report: true);
        }
    }

    /// <summary>The owner's profile (<c>model.add</c>), in place of one of the same id, and with <paramref name="makeDefault"/> the default.</summary>
    /// <exception cref="Ag1Exception">The store cannot be read or written.</exception>
    public void Put(ProviderProfile profile, bool makeDefault)
    {
        ArgumentNullException.ThrowIfNull(profile);
        lock (_gate)
        {
            (IReadOnlyList<ProviderProfile> owned, string? defaultId, _) = _store.Profiles();
            List<ProviderProfile> next = [.. owned];
            int at = next.FindIndex(own => Same(own, profile));
            if (at >= 0)
            {
                next[at] = profile;
            }
            else
            {
                next.Add(profile);
            }

            Persist(() => _store.WriteProfiles(next, makeDefault ? profile.Id : defaultId), report: true);
        }
    }

    /// <summary>
    /// Removes the owner's profile <paramref name="id"/> (<c>model.remove</c>); a built-in one of that id comes back as it ships.
    /// A default it was stops being one; a session that chose it takes the default at its next turn.
    /// </summary>
    /// <exception cref="Ag1Exception">The owner has no such profile, or the store cannot be read or written.</exception>
    public void Remove(string id)
    {
        lock (_gate)
        {
            (IReadOnlyList<ProviderProfile> owned, string? defaultId, string? problem) = _store.Profiles();
            if (problem is null && !owned.Any(own => string.Equals(own.Id, id, StringComparison.Ordinal)))
            {
                string why = HostProvider.BuiltIn.Any(builtIn => string.Equals(builtIn.Id, id, StringComparison.Ordinal))
                    ? $"'{id}' is built in and ships with the build; the owner's store has no profile of that id to remove."
                    : $"The owner's store has no profile '{id}'.";
                throw new Ag1Exception(ErrorCodes.EntityNotFound, why);
            }

            bool stays = HostProvider.BuiltIn.Any(builtIn => string.Equals(builtIn.Id, id, StringComparison.Ordinal));
            Persist(() => _store.WriteProfiles([.. owned.Where(own => !string.Equals(own.Id, id, StringComparison.Ordinal))], string.Equals(defaultId, id, StringComparison.Ordinal) && !stays ? null : defaultId), report: true);
        }
    }

    /// <summary>Drops the choice of a session that was closed. A store that cannot be written keeps it, which is harmless.</summary>
    public void Forget(SessionId session)
    {
        lock (_gate)
        {
            Persist(() => _store.WriteChoice(session, null));
        }
    }

    /// <summary>
    /// Whether a request to <paramref name="origin"/> on loopback (or, with <paramref name="privateNetwork"/>, on the owner's network)
    /// goes to a profile the catalog holds: the only way the Host's egress reaches anything but a public address (P1).
    /// </summary>
    public bool Owns(string origin, bool privateNetwork) =>
        View().Profiles.Any(entry => (privateNetwork ? entry.Profile.Private : entry.Profile.Local) && string.Equals(entry.Profile.Origin, origin, StringComparison.Ordinal));

    /// <summary>
    /// The effort a choice and a profile ask for. For a profile whose reasoning follows the catalog, a level of its model only: the
    /// session's, else the owner's level for new sessions of the model (<paramref name="owners"/>, 2026-12-03), else the profile's, else
    /// high where the model has it (P11), else the model's default; none when the model has no level this build sends, so that nothing
    /// is sent. A level a switch of model made invalid falls back so. Otherwise, as before the catalog: the session's, else the owner's,
    /// else the profile's, else high (P11).
    /// </summary>
    private static ModelEffort EffortOf(string? chosen, string? owners, ProviderProfile profile, EntryFacts facts)
    {
        if (!facts.Wired)
        {
            return ModelEffortWords.TryParse(chosen, out ModelEffort own) || ModelEffortWords.TryParse(owners, out own) || ModelEffortWords.TryParse(profile.Effort, out own) ? own : ModelEffort.High;
        }

        IReadOnlyList<string> levels = facts.Choosable;
        string? level = new[] { chosen, owners, profile.Effort, "high", facts.Model?.Facts.Default }.FirstOrDefault(word => word is not null && levels.Contains(word, StringComparer.Ordinal));
        return ModelEffortWords.TryParse(level, out ModelEffort effort) ? effort : ModelEffort.None;
    }

    private static bool Same(ProviderProfile one, ProviderProfile other) => string.Equals(one.Id, other.Id, StringComparison.Ordinal);

    /// <summary>Runs a write of the store; a failed one is the owner's error to see with <paramref name="report"/>, and otherwise changes nothing that matters now.</summary>
    private static void Persist(Action write, bool report = false)
    {
        try
        {
            write();
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            if (report)
            {
                throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"The provider store could not be written ({failed.GetType().Name}: {failed.Message}).", failed);
            }
        }
    }
}
