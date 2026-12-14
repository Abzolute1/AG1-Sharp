using Ag1.Domain.Containment;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// What a granted toolchain directory is, read from what it holds, and what it puts on the contained search path (audit
/// 2026-12-02, T1, T2 and C4). The same answer serves the launcher's <c>PATH</c>, the executables it resolves, and the
/// programs verifiers and <c>repo</c> pin, so that all three see one set of programs.
/// </summary>
public static class ToolchainLayout
{
    /// <summary>The subdirectories of a toolchain that hold its programs, in the order they are searched after the root.</summary>
    private static readonly string[] ProgramDirectories = ["bin", "cmd", "Scripts"];

    /// <summary>How many package directories of a NuGet folder are looked into before it is judged not to be one.</summary>
    private const int NuGetProbe = 16;

    /// <summary>
    /// The role of <paramref name="directory"/>: a package cache when it has its ecosystem's layout (npm's <c>_cacache</c>,
    /// Cargo's <c>index</c> and <c>cache</c>, pip's <c>http</c> or <c>http-v2</c>, Go's <c>cache\download</c>, rustup's <c>toolchains</c> and <c>settings.toml</c>, or NuGet's
    /// <c>&lt;id&gt;\&lt;version&gt;\.nupkg.metadata</c>), and otherwise programs.
    /// </summary>
    public static ToolchainRole RoleOf(string directory)
    {
        if (Directory.Exists(Path.Combine(directory, "_cacache")))
        {
            return ToolchainRole.NpmCache;
        }

        if (Directory.Exists(Path.Combine(directory, "index")) && Directory.Exists(Path.Combine(directory, "cache")))
        {
            return ToolchainRole.CargoRegistry;
        }

        if (Directory.Exists(Path.Combine(directory, "http-v2")) || Directory.Exists(Path.Combine(directory, "http")))
        {
            return ToolchainRole.PipCache;
        }

        if (Directory.Exists(Path.Combine(directory, "cache", "download")))
        {
            return ToolchainRole.GoModules;
        }

        if (Directory.Exists(Path.Combine(directory, "toolchains")) && File.Exists(Path.Combine(directory, "settings.toml")))
        {
            return ToolchainRole.RustupHome;
        }

        return IsNuGetFolder(directory) ? ToolchainRole.NuGetPackages : ToolchainRole.Programs;
    }

    /// <summary>
    /// The directories a toolchain of <paramref name="role"/> at <paramref name="directory"/> puts on the search path: for
    /// programs, the root and those of its <c>bin</c>, <c>cmd</c> and <c>Scripts</c> that exist, in that order; for a
    /// package cache, none.
    /// </summary>
    public static IReadOnlyList<string> SearchDirectories(string directory, ToolchainRole role) => role != ToolchainRole.Programs
        ? []
        : [directory, .. ProgramDirectories.Select(name => Path.Combine(directory, name)).Where(Directory.Exists)];

    /// <summary>The search directories of every grant, in the grants' order (path order): the contained search path after the system's.</summary>
    public static IReadOnlyList<string> SearchDirectories(IEnumerable<ToolchainGrant> toolchains) =>
        [.. toolchains.SelectMany(static grant => SearchDirectories(grant.Path, RoleOf(grant.Path)))];

    /// <summary>
    /// Whether <paramref name="grant"/> added an access entry of its own: its directory has one for the toolchain capability
    /// now and had none before. False for a directory every container could already read, which the grant never changed.
    /// </summary>
    public static bool EntryAdded(ToolchainGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        try
        {
            return !grant.PreGrantSddl.Contains(grant.CapabilitySid, StringComparison.OrdinalIgnoreCase) && Directory.Exists(grant.Path) && DirectoryAcl.HasEntry(grant.Path, grant.CapabilitySid);
        }
        catch (Ag1.Domain.Errors.ContainmentException)
        {
            return false;
        }
    }

    private static bool IsNuGetFolder(string directory)
    {
        try
        {
            return new DirectoryInfo(directory).EnumerateDirectories().Take(NuGetProbe)
                .Any(static package => package.EnumerateDirectories().Take(1).Any(static version => File.Exists(Path.Combine(version.FullName, ".nupkg.metadata"))));
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
