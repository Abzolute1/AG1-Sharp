using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;

namespace Ag1.Host.Skills;

/// <summary>
/// The skills AG1 knows of (skills of 2026-12-10): the folders of AG1's own store, <c>skills</c> in the data folder, of the workspaces the
/// owner approved and, once the owner turned them on, of the owner's own folders (<see cref="SkillSources"/>), each read afresh at every
/// look, with the state the owner gave it. Whatever its source, a skill is served only while its folder has the digest it was enabled
/// with: a folder rewritten afterwards, by anyone, by a command that ran with the owner's full rights among them, so that what it wrote
/// would persist into later sessions, is shown as changed, with the files that changed, and is not served until the owner enables it
/// again, which is one action. One skill of a name is enabled at a time, the one at the folder enabled; another of the name is listed
/// with a note that says which is. Changes are made one at a time. Thread-safe.
/// </summary>
internal sealed class SkillLibrary
{
    private readonly Lock _gate = new();

    /// <summary>
    /// A library whose store is <c>skills</c> in <paramref name="dataDirectory"/>, whose states are <paramref name="states"/>, whose
    /// owner's own folders are below <paramref name="home"/>, and whose bundled skills are in <paramref name="bundled"/>; none without them.
    /// </summary>
    public SkillLibrary(string dataDirectory, SkillStates states, string? home = null, string? bundled = null)
    {
        ArgumentNullException.ThrowIfNull(dataDirectory);
        Store = Path.Combine(dataDirectory, "skills");
        States = states;
        Home = home;
        Bundled = bundled;
        Shelves = new SkillShelfSource(this);
    }

    /// <summary>The installation's folder of the skills AG1 ships; null for none.</summary>
    public string? Bundled { get; }

    /// <summary>The owner's profile folder, below which are the owner's own skill folders; null for none.</summary>
    public string? Home { get; }

    /// <summary>The Host's data folder, which holds the store and the sessions' folders.</summary>
    public string DataDirectory => Path.GetDirectoryName(Store)!;

    /// <summary>Where sessions find the skills served; one for the library, so that two turns' shelves of the same skills are equal.</summary>
    public SkillShelfSource Shelves { get; }

    /// <summary>The library of the data folder <paramref name="dataDirectory"/>: its store and its <c>skills.json</c>.</summary>
    public static SkillLibrary In(string dataDirectory, string? home = null, string? bundled = null) => new(dataDirectory, new SkillStates(dataDirectory), home, bundled);

    /// <summary>AG1's own folder of skills.</summary>
    public string Store { get; }

    /// <summary>Which skills the owner enabled.</summary>
    public SkillStates States { get; }

    /// <summary>
    /// Every skill as it is now, by name and then in the order of its sources; a folder whose name another of the same source took first is
    /// unusable.
    /// </summary>
    public IReadOnlyList<SkillEntry> Scan()
    {
        var entries = new List<SkillEntry>();
        foreach (SkillRoot root in SkillSources.Roots(Store, States, Home, Bundled))
        {
            var taken = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string folder in Folders(root.Path))
            {
                SkillFolder read = SkillFolderScan.Read(folder);
                if (read.Problem is null && !taken.TryAdd(read.Name, folder))
                {
                    read = read with { Skill = null, Problem = $"another skill, in {taken[read.Name]}, has its name {read.Name}" };
                }

                entries.Add(StateOf(read, root) with { Workspace = root.Workspace });
            }
        }

        return [.. entries.Select((entry, order) => (entry, order)).OrderBy(static one => one.entry.Name, StringComparer.Ordinal).ThenBy(static one => one.order).Select(static one => one.entry)];
    }

    /// <summary>The skill named <paramref name="name"/> as it is now, of the source <paramref name="from"/> when it is given.</summary>
    /// <exception cref="Ag1Exception">No skill has that name, or more than one does and <paramref name="from"/> does not say which.</exception>
    public SkillEntry Find(string name, string? from = null)
    {
        List<SkillEntry> named = [.. Scan().Where(entry => string.Equals(entry.Name, name, StringComparison.Ordinal) && (from is null || string.Equals(entry.Source, from, StringComparison.Ordinal)))];
        return named.Count switch
        {
            0 => throw new Ag1Exception(ErrorCodes.SkillUnknown, $"No skill is named {name}{(from is null ? string.Empty : " in the source " + from)}; 'ag1s skill list' shows them."),
            1 => named[0],
            _ => named.FirstOrDefault(static entry => entry.State is SkillMethods.Enabled or SkillMethods.Changed) is { } enabled && from is null && !Ambiguous(named)
                ? enabled
                : throw new Ag1Exception(ErrorCodes.SkillUnknown, $"{named.Count} skills are named {name}, from {string.Join(" and ", named.Select(static entry => entry.Source + " (" + entry.Folder.Path + ")"))}; say which with --from <source>."),
        };
    }

    private static bool Ambiguous(List<SkillEntry> named) => named.Select(static entry => entry.Source).Distinct(StringComparer.Ordinal).Count() < named.Count;

    /// <summary>Copies the skill at <paramref name="request"/>'s path into the store; it is not enabled by this.</summary>
    /// <exception cref="Ag1Exception">The folder is not a skill AG1 can use, the store has one of its name and it is not to be replaced, or it changed while it was copied.</exception>
    public SkillEntry Install(SkillInstallBody request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            return SkillInstaller.Install(Store, request.Path, request.Replace == true, StateOf);
        }
    }

    /// <summary>Enables the skill named <paramref name="name"/> as its folder is now.</summary>
    /// <exception cref="Ag1Exception">No skill has that name, or AG1 cannot use it.</exception>
    public SkillEntry Enable(string name, string? from = null)
    {
        lock (_gate)
        {
            SkillEntry entry = Find(name, from);
            if (entry.Problem is { } problem)
            {
                throw new Ag1Exception(ErrorCodes.SkillUnusable, $"The skill {name} cannot be enabled: {problem}.");
            }

            if (string.Equals(entry.Source, SkillSources.Bundled, StringComparison.Ordinal))
            {
                // A bundled skill is served as AG1 shipped it, never as it is when it differs: enabling it again only undoes a disable.
                if (BundledManifest.Check(Bundled!, entry.Folder).Problem is { } shipped)
                {
                    throw new Ag1Exception(ErrorCodes.SkillUnusable, $"The skill {name} cannot be enabled: {shipped}.");
                }

                States.Set(entry.Name, null);
                States.Withhold(entry.Name, withheld: false);
                return Find(name, entry.Source);
            }

            States.Set(entry.Name, new EnabledSkill(entry.Source, entry.Folder.Path, entry.Folder.Digest!, entry.Folder.Files));
            return Find(name, entry.Source);
        }
    }

    /// <summary>Disables the skill named <paramref name="name"/>; its folder stays.</summary>
    /// <exception cref="Ag1Exception">No skill has that name and none of it is enabled.</exception>
    public void Disable(string name)
    {
        lock (_gate)
        {
            if (States.Of(name) is null && !Scan().Any(entry => string.Equals(entry.Name, name, StringComparison.Ordinal)))
            {
                throw new Ag1Exception(ErrorCodes.SkillUnknown, $"No skill is named {name}; 'ag1s skill list' shows them.");
            }

            // The one served is disabled: the skill of the name the owner enabled, or else the bundled one, which is then withheld.
            bool chosen = States.Of(name) is not null;
            States.Set(name, null);
            if (!chosen && Bundled is not null && Directory.Exists(Path.Combine(Bundled, name)))
            {
                States.Withhold(name, withheld: true);
            }
        }
    }

    /// <summary>Deletes the skill named <paramref name="name"/> from the store, and its state.</summary>
    /// <exception cref="Ag1Exception">No skill of the store has that name.</exception>
    public void Remove(string name)
    {
        lock (_gate)
        {
            SkillEntry entry = Find(name, SkillSources.Store);
            Directory.Delete(entry.Folder.Path, recursive: true);
            States.Set(entry.Name, null);
        }
    }

    /// <summary>Turns the listing of the owner's own skill folders on or off.</summary>
    public void ListUserFolders(bool on)
    {
        lock (_gate)
        {
            States.UserFolders = on;
        }
    }

    /// <summary>Approves the skill folders of the workspace <paramref name="root"/>, or, with <paramref name="approved"/> false, withdraws it.</summary>
    /// <exception cref="Ag1Exception">The folder does not exist.</exception>
    public void ApproveProject(string root, bool approved)
    {
        ArgumentNullException.ThrowIfNull(root);
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (approved && !Directory.Exists(full))
        {
            throw new Ag1Exception(ErrorCodes.SkillRefused, $"There is no folder {full} whose skills could be approved.");
        }

        lock (_gate)
        {
            States.Approve(full, approved);
        }
    }

    /// <summary>The folders of a source, but for those it keeps for itself, whose names start with a dot.</summary>
    private static IEnumerable<string> Folders(string root) =>
        Directory.Exists(root)
            ? Directory.EnumerateDirectories(root).Where(static folder => !Path.GetFileName(folder).StartsWith('.')).Order(StringComparer.Ordinal)
            : [];

    private SkillEntry StateOf(SkillFolder read) => StateOf(read, new SkillRoot(SkillSources.Store, Store, null));

    private SkillEntry StateOf(SkillFolder read, SkillRoot root)
    {
        string source = root.Source;
        if (read.Problem is { } problem)
        {
            return new SkillEntry(read, source, SkillMethods.Unusable, problem);
        }

        if (string.Equals(source, SkillSources.Bundled, StringComparison.Ordinal))
        {
            return BundledState(read, root);
        }

        if (States.Of(read.Name) is not { } enabled)
        {
            return new SkillEntry(read, source, SkillMethods.Disabled);
        }

        if (!string.Equals(Path.TrimEndingDirectorySeparator(enabled.Folder), Path.TrimEndingDirectorySeparator(read.Path), StringComparison.OrdinalIgnoreCase))
        {
            return new SkillEntry(read, source, SkillMethods.Disabled) { Note = $"the skill of this name enabled is the one from {enabled.Source}, in {enabled.Folder}" };
        }

        return string.Equals(enabled.Digest, read.Digest, StringComparison.Ordinal)
            ? new SkillEntry(read, source, SkillMethods.Enabled)
            : new SkillEntry(read, source, SkillMethods.Changed, Changed: Kernel.Skills.SkillDigest.Changed(enabled.Files, read.Files));
    }

    /// <summary>
    /// A bundled skill: served as AG1 shipped it unless the owner disabled it or enabled another of its name; not served when its folder
    /// differs from what the installation's manifest names.
    /// </summary>
    private SkillEntry BundledState(SkillFolder read, SkillRoot root)
    {
        if (States.Of(read.Name) is { } other && !string.Equals(Path.TrimEndingDirectorySeparator(other.Folder), Path.TrimEndingDirectorySeparator(read.Path), StringComparison.OrdinalIgnoreCase))
        {
            return new SkillEntry(read, root.Source, SkillMethods.Disabled) { Note = $"the skill of this name enabled is the one from {other.Source}, in {other.Folder}" };
        }

        if (States.Withheld.Contains(read.Name, StringComparer.Ordinal))
        {
            return new SkillEntry(read, root.Source, SkillMethods.Disabled);
        }

        (string? problem, IReadOnlyList<string> changed) = BundledManifest.Check(root.Path, read);
        return problem is null
            ? new SkillEntry(read, root.Source, SkillMethods.Enabled) { Note = "served as AG1 shipped it" }
            : new SkillEntry(read, root.Source, SkillMethods.Changed, Changed: changed) { Note = problem };
    }
}
