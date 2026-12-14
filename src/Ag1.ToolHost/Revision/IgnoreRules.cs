using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Paths;

namespace Ag1.ToolHost.Revision;

/// <summary>
/// What a source revision leaves out (P4.4 contract 9; plan revision 39, V2, made position-aware by the audit of
/// 2026-12-02, G1 and G9): the default directories, each only where its ecosystem puts it, and the patterns of
/// <c>.ag1s/ignore</c> — a literal directory ending in <c>/</c>, or a <c>*</c> glob over the file's relative path when it
/// holds a <c>/</c> and over its name, at any depth, when it does not. Names are compared without case. A file that is
/// not UTF-8 or breaks a limit refuses the revision: it never guesses what was meant.
/// </summary>
/// <remarks>
/// A default name never hides a directory merely by its name: <c>src/bin</c> of a Rust crate, a Go package called
/// <c>dist</c> or a <c>target</c> folder of sources all count. Only what a tool writes, where it writes it, is left out:
/// <list type="bullet">
/// <item><c>.git</c>, <c>.vs</c> and the caches of Python's tools at any depth; they hold no source by construction;</item>
/// <item><c>bin</c>, <c>obj</c> and <c>TestResults</c> beside an MSBuild project file (<c>*.csproj</c>, <c>*.fsproj</c>, any <c>*.*proj</c>);</item>
/// <item><c>target</c> beside <c>Cargo.toml</c> or <c>pom.xml</c>; <c>node_modules</c> and <c>coverage</c> beside <c>package.json</c>;</item>
/// <item><c>dist</c>, <c>build</c>, <c>.venv</c> and <c>venv</c> beside a Python project file, and <c>dist</c> beside <c>package.json</c>;</item>
/// <item>at the root: <c>dist</c>, <c>TestResults</c>, <c>htmlcov</c>, <c>.venv</c>, <c>.tox</c>, and the CMake build trees
/// <c>build</c>, <c>out</c> and <c>cmake-build-*</c> beside a root <c>CMakeLists.txt</c>.</item>
/// </list>
/// Where a default applies depends on files the model can write, so the places it applies are part of the rules'
/// <see cref="FingerprintAsync">fingerprint</see>, which a goal pins in its verifier configuration.
/// </remarks>
internal sealed class IgnoreRules
{
    public const string FilePath = ".ag1s/ignore";
    public const int MaxPatterns = 1_000, MaxUnits = 260;

    /// <summary>Names the version of the defaults in every fingerprint: a change of them is a change of the rules.</summary>
    public const string DefaultsVersion = "ag1s-ignore-defaults-2";

    private const int MaxFileBytes = 1024 * 1024;

    private static readonly string[] Anywhere = [".git", ".vs", "__pycache__", ".pytest_cache", ".mypy_cache", ".ruff_cache"];
    private static readonly string[] AtRoot = ["dist", "TestResults", "htmlcov", ".venv", ".tox"];
    private static readonly string[] BesideMsBuild = ["bin", "obj", "TestResults"];
    private static readonly string[] BesideCargoOrMaven = ["target"];
    private static readonly string[] BesideNode = ["node_modules", "coverage", "dist"];
    private static readonly string[] BesidePython = ["dist", "build", ".venv", "venv"];
    private static readonly string[] BesideRootCmake = ["build", "out"];
    private static readonly string[] PythonMarkers = ["pyproject.toml", "setup.py", "setup.cfg"];
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string[] _directories;
    private readonly string[] _pathGlobs;
    private readonly string[] _nameGlobs;

    private IgnoreRules(string[] directories, string[] pathGlobs, string[] nameGlobs, string? fileSha256)
    {
        _directories = directories;
        _pathGlobs = pathGlobs;
        _nameGlobs = nameGlobs;
        FileSha256 = fileSha256;
    }

    /// <summary>The defaults alone.</summary>
    public static IgnoreRules None { get; } = new([], [], [], fileSha256: null);

    /// <summary>The SHA-256 of <c>.ag1s/ignore</c> as lower-case hex; null when there is none.</summary>
    public string? FileSha256 { get; }

    /// <summary>The workspace's rules: the defaults and <c>.ag1s/ignore</c> when it exists.</summary>
    public static async Task<IgnoreRules> ReadAsync(WorkspaceHandle workspace, CancellationToken cancellationToken)
    {
        FileStream file;
        try
        {
            file = workspace.OpenRead(FilePath);
        }
        catch (WorkspacePathException absent) when (absent.Code == ErrorCodes.PathNotFound)
        {
            return None;
        }

        await using (file.ConfigureAwait(false))
        {
            if (file.Length > MaxFileBytes)
            {
                throw Invalid($"it is larger than {MaxFileBytes} bytes");
            }

            byte[] content = new byte[file.Length];
            await file.ReadExactlyAsync(content, cancellationToken).ConfigureAwait(false);
            return Parse(content);
        }
    }

    /// <summary>
    /// The fingerprint of the rules in force (audit G1): SHA-256, as lower-case hex, over the version of the defaults,
    /// the digest of <c>.ag1s/ignore</c>, and one line per directory the walk enters where a default applies, with the
    /// names it leaves out there. It changes when the ignore file changes, and when a project file appears or goes
    /// where it would hide or show a directory; it does not change when a build creates or deletes its output.
    /// </summary>
    public static async Task<string> FingerprintAsync(WorkspaceHandle workspace, SourceLimits limits, CancellationToken cancellationToken)
    {
        IgnoreRules rules = await ReadAsync(workspace, cancellationToken).ConfigureAwait(false);
        var anchors = new List<string>();
        SourceWalk.Files(workspace, rules, limits, content: false, cancellationToken, anchors);
        var text = new StringBuilder(DefaultsVersion).Append('\n');
        text.Append("file ").Append(rules.FileSha256 ?? "none").Append('\n');
        foreach (string anchor in anchors.Order(StringComparer.Ordinal))
        {
            text.Append(anchor).Append('\n');
        }

        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>The rules a file's bytes state.</summary>
    public static IgnoreRules Parse(ReadOnlySpan<byte> content)
    {
        string text;
        try
        {
            text = Strict.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            throw Invalid("it is not UTF-8 text");
        }

        string[] patterns = [.. text.Split('\n').Select(static line => line.TrimEnd('\r').Trim()).Where(static line => line.Length > 0 && !line.StartsWith('#'))];
        if (patterns.Length > MaxPatterns)
        {
            throw Invalid($"it holds more than {MaxPatterns} patterns");
        }

        if (patterns.FirstOrDefault(static pattern => pattern.Length > MaxUnits || pattern.Any(char.IsControl)) is { } bad)
        {
            throw Invalid($"the pattern '{bad[..Math.Min(bad.Length, 40)]}' is longer than {MaxUnits} characters or holds a control character");
        }

        return new IgnoreRules(
            [.. patterns.Where(static pattern => pattern.EndsWith('/')).Select(static pattern => pattern.TrimEnd('/'))],
            [.. patterns.Where(static pattern => !pattern.EndsWith('/') && pattern.Contains('/', StringComparison.Ordinal))],
            [.. patterns.Where(static pattern => !pattern.Contains('/', StringComparison.Ordinal))],
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content)));
    }

    /// <summary>
    /// The default names left out among the subdirectories of a directory whose entries are <paramref name="entries"/>:
    /// the ones its project files, or its being the root, put there. The names that apply at any depth are not listed.
    /// </summary>
    public static IReadOnlySet<string> DefaultsAt(bool root, IReadOnlyList<WorkspaceEntry> entries)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool cmake = false;
        foreach (WorkspaceEntry entry in entries.Where(static entry => !entry.IsDirectory && !entry.IsReparsePoint))
        {
            string name = entry.Name;
            if (IsMsBuildProject(name))
            {
                names.UnionWith(BesideMsBuild);
            }
            else if (Is(name, "Cargo.toml") || Is(name, "pom.xml"))
            {
                names.UnionWith(BesideCargoOrMaven);
            }
            else if (Is(name, "package.json"))
            {
                names.UnionWith(BesideNode);
            }
            else if (PythonMarkers.Any(marker => Is(name, marker)))
            {
                names.UnionWith(BesidePython);
            }
            else if (Is(name, "CMakeLists.txt"))
            {
                cmake = true;
            }
        }

        if (root)
        {
            names.UnionWith(AtRoot);
            if (cmake)
            {
                names.UnionWith(BesideRootCmake);
                names.Add(CmakeBuildPrefix + "*");
            }
        }

        return names;
    }

    /// <summary>
    /// Whether the directory at <paramref name="path"/>, named <paramref name="name"/>, is left out with all it holds;
    /// <paramref name="defaults"/> are the names its parent's <see cref="DefaultsAt"/> gave.
    /// </summary>
    public bool IgnoresDirectory(string path, string name, IReadOnlySet<string> defaults) =>
        Anywhere.Contains(name, StringComparer.OrdinalIgnoreCase)
        || defaults.Contains(name)
        || (defaults.Contains(CmakeBuildPrefix + "*") && name.StartsWith(CmakeBuildPrefix, StringComparison.OrdinalIgnoreCase))
        || _directories.Contains(path, StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the file at <paramref name="path"/>, named <paramref name="name"/>, is left out.</summary>
    public bool IgnoresFile(string path, string name) =>
        _pathGlobs.Any(glob => PathGlob.Wildcard(glob, path) && Segments(glob) == Segments(path)) || _nameGlobs.Any(glob => PathGlob.Wildcard(glob, name))
        || (!path.Contains('/', StringComparison.Ordinal) && Is(name, ".coverage"));

    private const string CmakeBuildPrefix = "cmake-build-";

    /// <summary>An MSBuild project file: a name whose extension ends in <c>proj</c>, such as <c>.csproj</c> or <c>.vcxproj</c>.</summary>
    private static bool IsMsBuildProject(string name) =>
        Path.GetExtension(name) is { Length: > 4 } extension && extension.EndsWith("proj", StringComparison.OrdinalIgnoreCase) && extension.Skip(1).All(char.IsAsciiLetter);

    private static bool Is(string name, string expected) => string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);

    private static int Segments(string path) => path.Count(static one => one == '/');

    private static ToolException Invalid(string why) => new(ErrorCodes.IgnoreFileInvalid, $"{FilePath} cannot be used: {why}. No revision is given while it is so.");
}
