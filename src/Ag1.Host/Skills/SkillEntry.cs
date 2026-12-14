namespace Ag1.Host.Skills;

/// <summary>A skill AG1 knows of, as one look saw it (skills of 2026-12-10): its folder, where it lives, and its state.</summary>
/// <param name="Folder">Its folder as read.</param>
/// <param name="Source">Where it lives: <c>ag1</c> for AG1's own store.</param>
/// <param name="State">One of <c>enabled</c>, <c>disabled</c>, <c>changed</c> or <c>unusable</c>.</param>
/// <param name="Problem">Why AG1 cannot use it; null unless it is unusable.</param>
/// <param name="Changed">When it changed since it was enabled, the files that did; null otherwise.</param>
internal sealed record SkillEntry(SkillFolder Folder, string Source, string State, string? Problem = null, IReadOnlyList<string>? Changed = null)
{
    /// <summary>For a project's skill, the workspace it belongs to, whose sessions alone are given it; null otherwise.</summary>
    public string? Workspace { get; init; }

    /// <summary>What the owner should know besides its state, such as that another skill of its name is the one enabled; null when nothing.</summary>
    public string? Note { get; init; }

    /// <summary>Whether a session of <paramref name="workspace"/> may be given it: every skill but another workspace's.</summary>
    public bool For(string? workspace) => Workspace is null || (workspace is not null && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace)), Workspace, StringComparison.OrdinalIgnoreCase));

    /// <summary>The name it is known by.</summary>
    public string Name => Folder.Name;
}
