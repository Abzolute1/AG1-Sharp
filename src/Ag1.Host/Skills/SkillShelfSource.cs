using System.Collections.Concurrent;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Skills;

namespace Ag1.Host.Skills;

/// <summary>
/// Where a session's turns find the skills (skills of 2026-12-10): the library, read again at every look. A skill is served only while
/// it is enabled and its folder has the digest it was enabled with, and a file of it only when its bytes, read now, are the ones the folder
/// was hashed with; the model is never served a skill only the owner may invoke.
/// </summary>
internal sealed class SkillShelfSource(SkillLibrary library) : ISkillSource
{
    private readonly ConcurrentDictionary<SessionId, SessionSkills> _sessions = new();

    /// <summary>The shelf of the skills served now, read through this source, which stages no folder.</summary>
    public SkillShelf Shelf() => Shelf(this);

    /// <summary>
    /// The source of <paramref name="session"/>, of the workspace <paramref name="workspace"/> when it is known, which stages the folder of
    /// each skill it serves the session and serves a project's skill only to that project's sessions; one per session.
    /// </summary>
    public SessionSkills For(SessionId session, string? workspace = null) =>
        _sessions.AddOrUpdate(session, one => new SessionSkills(this, one, workspace), (one, known) => workspace is null || string.Equals(known.Workspace, workspace, StringComparison.OrdinalIgnoreCase) ? known : new SessionSkills(this, one, workspace));

    /// <summary>How many sessions have a source now: one for each session given skills that has not been closed.</summary>
    public int Sessions => _sessions.Count;

    /// <summary>
    /// Forgets the source of <paramref name="session"/>, which was closed, so that a Host that runs for weeks keeps none of the sessions it
    /// closed; a session loaded again is given a new one by <see cref="For"/>.
    /// </summary>
    public void Forget(SessionId session) => _sessions.TryRemove(session, out _);

    /// <summary>The shelf of the skills served now to a session of <paramref name="workspace"/>, read through <paramref name="source"/>.</summary>
    public SkillShelf Shelf(ISkillSource source, string? workspace = null) =>
        new([.. library.Scan().Where(entry => string.Equals(entry.State, SkillMethods.Enabled, StringComparison.Ordinal) && entry.Folder.Skill is not null && entry.For(workspace))
            .Select(static entry => new SkillListing(entry.Name, entry.Folder.Skill!.Listing, entry.Folder.Digest!, entry.Folder.Skill.ModelInvocable, entry.Folder.Skill.UserInvocable))], source);

    /// <inheritdoc />
    public SkillLookup Look(string name, string? file) => Served(name, file, owner: false);

    /// <summary>
    /// The skill named <paramref name="name"/> and its file <paramref name="file"/> as they are now; for the <paramref name="owner"/>, a skill
    /// only the owner invokes is served too.
    /// </summary>
    public SkillLookup Served(string name, string? file, bool owner, SessionId? session = null)
    {
        // Of the skills of the name the session may be given, the one enabled, or the first; another workspace's is not this session's.
        string? workspace = session is { } known && _sessions.TryGetValue(known, out SessionSkills? skills) ? skills.Workspace : null;
        SkillEntry[] named = [.. library.Scan().Where(entry => string.Equals(entry.Name, name, StringComparison.Ordinal) && entry.For(workspace))];
        SkillEntry? entry = named.FirstOrDefault(static entry => entry.State is SkillMethods.Enabled or SkillMethods.Changed) ?? named.FirstOrDefault();
        var lookup = new SkillLookup(SkillLookupState.Unknown, name) { File = file, From = entry?.Source ?? SkillSources.Store };
        switch (entry?.State)
        {
            case null:
                return lookup;
            case SkillMethods.Unusable:
                return lookup with { State = SkillLookupState.Unusable, Problem = entry.Problem };
            case SkillMethods.Disabled:
                return lookup with { State = SkillLookupState.Disabled };
            case SkillMethods.Changed:
                return lookup with { State = SkillLookupState.Changed };
        }

        if (!owner && entry.Folder.Skill is { ModelInvocable: false })
        {
            return lookup with { State = SkillLookupState.OwnerOnly };
        }

        IReadOnlyList<string> others = [.. entry.Folder.Files.Select(static one => one.Path).Where(static path => !string.Equals(path, SkillFolderScan.MainFile, StringComparison.OrdinalIgnoreCase) && SkillFolderRule.Reaches(path))];
        lookup = lookup with { Digest = entry.Folder.Digest, Files = others };
        if (file is null)
        {
            // The session is given the skill's whole folder in its sandbox with its instructions (slice 5).
            (string? directory, string? refusal) = session is { } staged ? SkillStaging.Stage(library.DataDirectory, staged, entry.Folder) : (null, null);
            return refusal is null
                ? lookup with { State = SkillLookupState.Served, Bytes = entry.Folder.Main, Directory = directory }
                : lookup with { State = SkillLookupState.Unusable, Problem = refusal };
        }

        SkillFile? listed = entry.Folder.Files.FirstOrDefault(one => string.Equals(one.Path, file, StringComparison.Ordinal))
            ?? entry.Folder.Files.FirstOrDefault(one => string.Equals(one.Path, file, StringComparison.OrdinalIgnoreCase));
        if (listed is null || !SkillFolderRule.Reaches(listed.Path))
        {
            return lookup with { State = SkillLookupState.NoFile };
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(Path.Combine(entry.Folder.Path, listed.Path.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return lookup with { State = SkillLookupState.Changed };
        }

        // Read after the folder was hashed: served only when it is still what was hashed.
        return string.Equals(Sha256Digest.Compute(bytes).ToString(), listed.Sha256, StringComparison.Ordinal)
            ? lookup with { State = SkillLookupState.Served, File = listed.Path, Bytes = bytes }
            : lookup with { State = SkillLookupState.Changed };
    }
}
