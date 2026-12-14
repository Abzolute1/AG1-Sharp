namespace Ag1.Host.Toolchains;

/// <summary>
/// Where the standard toolchains and package caches are installed on Windows (audit 2026-12-02, C4): the Host reads these
/// places and its own <c>PATH</c>, and never runs a program to find one. Each candidate is a directory and the kind of
/// install it is; whether it may be granted is the grant store's question.
/// </summary>
internal static class ToolchainCandidates
{
    /// <summary>The programs whose directory on the Host's <c>PATH</c> is proposed, and the kind each stands for.</summary>
    private static readonly (string Program, string Kind)[] OnPath =
    [
        ("dotnet.exe", "dotnet"), ("node.exe", "node"), ("python.exe", "python"), ("git.exe", "git"), ("go.exe", "go"), ("cmake.exe", "cmake"),
        ("ninja.exe", "ninja"), ("cargo.exe", "rust"), ("java.exe", "java"), ("mvn.cmd", "maven"), ("gradle.bat", "gradle"),
    ];

    /// <summary>
    /// Every candidate found, each directory once, in a fixed order: the well-known places by kind, then what the Host's
    /// <c>PATH</c> adds. The Microsoft Store's app aliases are never one.
    /// </summary>
    public static IReadOnlyList<(string Kind, string Path)> Find()
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var found = new List<(string Kind, string Path)>();

        Add(found, "dotnet", Variable("DOTNET_ROOT"), Path.Combine(programFiles, "dotnet"), Path.Combine(local, "Microsoft", "dotnet"));
        Add(found, "node", Path.Combine(programFiles, "nodejs"));
        Add(found, "node", [.. Children(Variable("NVM_HOME") ?? Path.Combine(roaming, "nvm"), "v*")]);
        Add(found, "node", [.. Children(Path.Combine(Variable("FNM_DIR") ?? Path.Combine(roaming, "fnm"), "node-versions"), "v*").Select(static version => Path.Combine(version, "installation"))]);
        Add(found, "node", [.. Children(Path.Combine(local, "Volta", "tools", "image", "node"), "*")]);
        Add(found, "python", [.. Children(Path.Combine(local, "Programs", "Python"), "Python3*"), .. Children(programFiles, "Python3*"), .. Children(Path.GetPathRoot(programFiles) ?? @"C:\", "Python3*")]);
        Add(found, "python", [.. Children(Path.Combine(profile, ".pyenv", "pyenv-win", "versions"), "*")]);
        Add(found, "rust", Path.Combine(Variable("CARGO_HOME") ?? Path.Combine(profile, ".cargo"), "bin"));
        Add(found, "rustup", Variable("RUSTUP_HOME") ?? Path.Combine(profile, ".rustup"));
        Add(found, "go", Variable("GOROOT"), Path.Combine(programFiles, "Go"));
        Add(found, "cmake", Path.Combine(programFiles, "CMake"));
        Add(found, "git", Path.Combine(programFiles, "Git"), Path.Combine(local, "Programs", "Git"));
        Add(found, "msvc", [.. VisualStudio(programFilesX86), .. VisualStudio(programFiles)]);
        Add(found, "java", Variable("JAVA_HOME"));
        Add(found, "java", [.. Children(Path.Combine(programFiles, "Java"), "jdk*"), .. Children(Path.Combine(programFiles, "Eclipse Adoptium"), "jdk*"), .. Children(Path.Combine(programFiles, "Microsoft"), "jdk*")]);
        Add(found, "maven", Variable("MAVEN_HOME"), Variable("M2_HOME"));
        Add(found, "gradle", Variable("GRADLE_HOME"));

        Add(found, "nuget-packages", Variable("NUGET_PACKAGES") ?? Path.Combine(profile, ".nuget", "packages"));
        Add(found, "npm-cache", Path.Combine(local, "npm-cache"));
        Add(found, "cargo-registry", Path.Combine(Variable("CARGO_HOME") ?? Path.Combine(profile, ".cargo"), "registry"));
        Add(found, "pip-cache", Path.Combine(local, "pip", "cache"));
        Add(found, "go-modules", Variable("GOMODCACHE") ?? Path.Combine(profile, "go", "pkg", "mod"));

        foreach (string directory in (Variable("PATH") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach ((string program, string kind) in OnPath)
            {
                if (Path.IsPathFullyQualified(directory) && File.Exists(Path.Combine(directory, program)))
                {
                    // A program in a bin, cmd or Scripts directory belongs to the install above it.
                    string leaf = Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));
                    Add(found, kind, leaf is "bin" or "cmd" or "Scripts" && kind is not "rust" ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(directory)) : directory);
                }
            }
        }

        return found;
    }

    private static void Add(List<(string Kind, string Path)> found, string kind, params string?[] directories)
    {
        foreach (string? directory in directories)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory))
            {
                continue;
            }

            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            bool store = full.Contains(@"\WindowsApps", StringComparison.OrdinalIgnoreCase);
            if (!store && Directory.Exists(full) && !found.Any(known => string.Equals(known.Path, full, StringComparison.OrdinalIgnoreCase)))
            {
                found.Add((kind, full));
            }
        }
    }

    /// <summary>The MSVC tool sets of Visual Studio and its Build Tools: <c>&lt;year&gt;\&lt;edition&gt;\VC\Tools\MSVC\&lt;version&gt;</c>.</summary>
    private static IEnumerable<string> VisualStudio(string programFiles) =>
        Children(Path.Combine(programFiles, "Microsoft Visual Studio"), "*")
            .SelectMany(static year => Children(year, "*"))
            .SelectMany(static edition => Children(Path.Combine(edition, "VC", "Tools", "MSVC"), "*"));

    private static IEnumerable<string> Children(string directory, string pattern)
    {
        try
        {
            return Directory.Exists(directory) ? Directory.GetDirectories(directory, pattern).Order(StringComparer.OrdinalIgnoreCase) : [];
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string? Variable(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;
}
