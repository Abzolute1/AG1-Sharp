namespace Ag1.Host.Skills;

/// <summary>
/// Where AG1 finds skills (skills of 2026-12-10, slice 6), in the order a list shows them: AG1's own store, always; the skills AG1 ships,
/// served as shipped unless the owner disabled them (<see cref="BundledManifest"/>); the <c>.claude/skills</c>
/// and <c>.agents/skills</c> folders of each workspace the owner approved; and the owner's own <c>~/.claude/skills</c> and
/// <c>~/.agents/skills</c>, only once the owner turned them on. Whatever the source, a skill is served only once the owner enabled it, and
/// only while its folder has the digest it had then.
/// </summary>
internal static class SkillSources
{
    /// <summary>The source of a skill in AG1's own store.</summary>
    public const string Store = "ag1";

    /// <summary>The source of a skill AG1 ships, in the installation's <c>skills</c>.</summary>
    public const string Bundled = Contracts.Ipc.SkillMethods.Bundled;

    /// <summary>The source of a skill in an approved workspace's folders.</summary>
    public const string Project = "project";

    /// <summary>The source of a skill in the owner's own folders.</summary>
    public const string User = "user";

    /// <summary>The folders below a root, a workspace or the owner's profile, that hold skills.</summary>
    public static IReadOnlyList<string> Folders { get; } = [Path.Combine(".claude", "skills"), Path.Combine(".agents", "skills")];

    /// <summary>Every folder that holds skills, with its source and, for a project, its workspace; AG1's bundled ones in <paramref name="bundled"/>.</summary>
    public static IReadOnlyList<SkillRoot> Roots(string store, SkillStates states, string? home, string? bundled = null)
    {
        ArgumentNullException.ThrowIfNull(states);
        List<SkillRoot> roots = [new SkillRoot(Store, store, null)];
        if (bundled is not null)
        {
            roots.Add(new SkillRoot(Bundled, bundled, null));
        }

        foreach (string project in states.Projects)
        {
            roots.AddRange(Folders.Select(folder => new SkillRoot(Project, Path.Combine(project, folder), project)));
        }

        if (states.UserFolders && home is not null)
        {
            roots.AddRange(Folders.Select(folder => new SkillRoot(User, Path.Combine(home, folder), null)));
        }

        return roots;
    }

    /// <summary>
    /// The owner's own skill folders that exist while they are not turned on, each with how many folders it holds: only the folders'
    /// names are read, so that the owner can be told they are there.
    /// </summary>
    public static IReadOnlyList<string> Unlisted(SkillStates states, string? home)
    {
        ArgumentNullException.ThrowIfNull(states);
        if (states.UserFolders || home is null)
        {
            return [];
        }

        return [.. Folders.Select(folder => Path.Combine(home, folder)).Where(Directory.Exists)
            .Select(static folder => $"{folder} ({Directory.EnumerateDirectories(folder).Count()} folders)")];
    }
}
