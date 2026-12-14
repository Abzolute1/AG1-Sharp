using Ag1.Domain.Containment;

namespace Ag1.Kernel.Subagents;

/// <summary>
/// What an implement child may write while it runs (parallel subagents of 2026-12-03): the workspace paths it claimed when it was
/// spawned, each a file or a folder and everything in it, or the whole workspace when it claimed none. Paths are compared component
/// by component with case ignored, as Windows compares them, and a path that does not pass the workspace's lexical rules is in no
/// claim. Two claims overlap when one path is the other or lies inside it; the whole workspace overlaps every claim.
/// </summary>
internal sealed class ChildClaims
{
    private readonly IReadOnlyList<string[]> _paths;

    private ChildClaims(IReadOnlyList<string[]> paths) => _paths = paths;

    /// <summary>The whole workspace: what a child that claims nothing has to itself.</summary>
    public static ChildClaims Whole { get; } = new([]);

    /// <summary>Whether this is the whole workspace.</summary>
    public bool IsWhole => _paths.Count == 0;

    /// <summary>The paths, as the journal records them: components joined by <c>/</c>, in the order given, each once.</summary>
    public IReadOnlyList<string> Paths => [.. _paths.Select(static path => string.Join('/', path))];

    /// <summary>The claims of <paramref name="claimed"/>; the whole workspace when it is null or names nothing usable.</summary>
    public static ChildClaims Of(IReadOnlyList<string>? claimed)
    {
        var paths = new List<string[]>();
        foreach (string claim in claimed ?? [])
        {
            if (WorkspacePath.TryParse(claim.TrimEnd('/', '\\'), out WorkspacePath? path, out _)
                && !paths.Exists(known => Same(known, [.. path.Components])))
            {
                paths.Add([.. path.Components]);
            }
        }

        return paths.Count == 0 ? Whole : new ChildClaims(paths);
    }

    /// <summary>Whether a write of <paramref name="path"/> is within these claims.</summary>
    public bool Covers(string? path) =>
        IsWhole || (WorkspacePath.TryParse(path, out WorkspacePath? parsed, out _) && _paths.Any(claim => Within(claim, [.. parsed.Components])));

    /// <summary>Whether a child with these claims and one with <paramref name="other"/> could write the same file.</summary>
    public bool Overlaps(ChildClaims other) =>
        IsWhole || other.IsWhole || _paths.Any(mine => other._paths.Any(theirs => Within(mine, theirs) || Within(theirs, mine)));

    /// <summary>The claims for a person or a model to read.</summary>
    public override string ToString() => IsWhole ? "the whole workspace" : string.Join(", ", Paths);

    private static bool Within(string[] claim, string[] path) =>
        claim.Length <= path.Length && claim.Select((component, index) => string.Equals(component, path[index], StringComparison.OrdinalIgnoreCase)).All(static same => same);

    private static bool Same(string[] one, string[] other) => one.Length == other.Length && Within(one, other);
}
