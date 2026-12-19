using System.Diagnostics;
using Ag1.Domain.Containment;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// Finds what this PC has to install and run packages with (the owner's request of 2026-12-03): Node.js and npm, uv and Docker, on the
/// owner's own search path and where their installers put them, and whether a folder is open to sandboxes (inside a toolchain grant).
/// </summary>
internal static class PackageRuntimes
{
    /// <summary>The facts of this PC, packages installed under <paramref name="root"/>, with the toolchain grants <paramref name="grants"/>.</summary>
    public static PackageFacts Facts(string root, IReadOnlyList<ToolchainGrant> grants, Func<string, string?> find, Func<IReadOnlyList<string>>? nodePaths = null)
    {
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(find);
        string? node = find("node.exe");
        string? cli = node is null ? null : Path.Combine(Path.GetDirectoryName(node)!, "node_modules", "npm", "bin", "npm-cli.js");
        IReadOnlyList<NodeRuntime> runtimes = nodePaths is null
            ? []
            : NodeRuntimes(nodePaths(), grants);
        return new PackageFacts(
            node,
            cli is not null && File.Exists(cli) ? cli : null,
            find("uv.exe"),
            find("docker.exe"),
            node is not null && IsOpen(Path.GetDirectoryName(node)!, grants),
            root,
            IsOpen(root, grants),
            runtimes);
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
        List<string> found = FindAll(program);
        return found.Count == 0 ? null : found[0];
    }

    /// <summary>Every ordinary Node.js installation, excluding app-private runtimes such as MSIX application dependencies.</summary>
    public static IReadOnlyList<string> FindNodePaths() => FindAll("node.exe");

    /// <summary>All stable paths of a program the native catalog may use, in PATH order and then ordinary installer locations.</summary>
    private static List<string> FindAll(string program)
    {
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string[] known = program.ToUpperInvariant() switch
        {
            "NODE.EXE" => [
                Path.Combine(local, "Programs", "nodejs"),
                Path.Combine(programs, "nodejs"),
                .. Children(Environment.GetEnvironmentVariable("NVM_HOME") ?? Path.Combine(roaming, "nvm"), "v*"),
                .. Children(Path.Combine(Environment.GetEnvironmentVariable("FNM_DIR") ?? Path.Combine(roaming, "fnm"), "node-versions"), "v*").Select(static version => Path.Combine(version, "installation")),
                .. Children(Path.Combine(local, "Volta", "tools", "image", "node"), "*"),
            ],
            "UV.EXE" => [Path.Combine(profile, ".local", "bin"), Path.Combine(profile, ".cargo", "bin")],
            "DOCKER.EXE" => [Path.Combine(programs, "Docker", "Docker", "resources", "bin")],
            "GH.EXE" => [Path.Combine(programs, "GitHub CLI")],
            _ => [],
        };
        IEnumerable<string> path = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var found = new List<string>();
        foreach (string folder in path.Concat(known))
        {
            try
            {
                string candidate = Path.Combine(Environment.ExpandEnvironmentVariables(folder.Trim('"')), program);
                if (Path.IsPathFullyQualified(candidate) && File.Exists(candidate) && !IsAppPrivate(candidate))
                {
                    string resolved = Path.GetFullPath(candidate);
                    if (!found.Contains(resolved, StringComparer.OrdinalIgnoreCase))
                    {
                        found.Add(resolved);
                    }
                }
            }
            catch (ArgumentException)
            {
                // A folder of the search path that is not a path is passed over.
            }
        }

        return found;
    }

    private static IReadOnlyList<NodeRuntime> NodeRuntimes(IEnumerable<string> paths, IReadOnlyList<ToolchainGrant> grants) => [.. paths
        .Where(static path => Path.IsPathFullyQualified(path) && File.Exists(path) && !IsAppPrivate(path))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(node =>
    {
        string folder = Path.GetDirectoryName(node)!;
        string npm = Path.Combine(folder, "node_modules", "npm", "bin", "npm-cli.js");
        return new NodeRuntime(node, VersionOf(node), File.Exists(npm) ? npm : null, IsOpen(folder, grants));
    })];

    private static Version? VersionOf(string executable)
    {
        try
        {
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(executable);
            return Version.TryParse(info.ProductVersion ?? info.FileVersion, out Version? version)
                ? new Version(version.Major, version.Minor, Math.Max(0, version.Build))
                : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsAppPrivate(string executable)
    {
        string windowsApps = Path.TrimEndingDirectorySeparator(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"));
        string path = Path.GetFullPath(executable);
        return path.StartsWith(windowsApps + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string[] Children(string folder, string pattern)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetDirectories(folder, pattern) : [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
        catch (IOException)
        {
            return [];
        }
    }
}
