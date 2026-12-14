using Ag1.Domain.Containment;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// Finds what this PC has to install and run packages with (the owner's request of 2026-12-03): Node.js and npm, uv and Docker, on the
/// owner's own search path and where their installers put them, and whether a folder is open to sandboxes (inside a toolchain grant).
/// </summary>
internal static class PackageRuntimes
{
    /// <summary>The facts of this PC, packages installed under <paramref name="root"/>, with the toolchain grants <paramref name="grants"/>.</summary>
    public static PackageFacts Facts(string root, IReadOnlyList<ToolchainGrant> grants, Func<string, string?> find)
    {
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(find);
        string? node = find("node.exe");
        string? cli = node is null ? null : Path.Combine(Path.GetDirectoryName(node)!, "node_modules", "npm", "bin", "npm-cli.js");
        return new PackageFacts(
            node,
            cli is not null && File.Exists(cli) ? cli : null,
            find("uv.exe"),
            find("docker.exe"),
            node is not null && IsOpen(Path.GetDirectoryName(node)!, grants),
            root,
            IsOpen(root, grants));
    }

    /// <summary>Whether <paramref name="folder"/> is a granted toolchain's folder or inside one.</summary>
    public static bool IsOpen(string folder, IReadOnlyList<ToolchainGrant> grants)
    {
        ArgumentNullException.ThrowIfNull(grants);
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return grants.Any(grant =>
        {
            string granted = Path.TrimEndingDirectorySeparator(Path.GetFullPath(grant.Path));
            return string.Equals(full, granted, StringComparison.OrdinalIgnoreCase) || full.StartsWith(granted + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        });
    }

    /// <summary>
    /// A program on the owner's own search path, or where its installer puts it: <c>node.exe</c> in Program Files\nodejs,
    /// <c>uv.exe</c> in the profile's <c>.local\bin</c>, <c>docker.exe</c> in Docker Desktop's resources, <c>gh.exe</c> in Program
    /// Files\GitHub CLI. Null when it is nowhere.
    /// </summary>
    public static string? Find(string program)
    {
        ArgumentNullException.ThrowIfNull(program);
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] known = program.ToUpperInvariant() switch
        {
            "NODE.EXE" => [Path.Combine(programs, "nodejs")],
            "UV.EXE" => [Path.Combine(profile, ".local", "bin"), Path.Combine(profile, ".cargo", "bin")],
            "DOCKER.EXE" => [Path.Combine(programs, "Docker", "Docker", "resources", "bin")],
            "GH.EXE" => [Path.Combine(programs, "GitHub CLI")],
            _ => [],
        };
        IEnumerable<string> path = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string folder in path.Concat(known))
        {
            try
            {
                string candidate = Path.Combine(Environment.ExpandEnvironmentVariables(folder.Trim('"')), program);
                if (Path.IsPathFullyQualified(candidate) && File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
            catch (ArgumentException)
            {
                // A folder of the search path that is not a path is passed over.
            }
        }

        return null;
    }
}
