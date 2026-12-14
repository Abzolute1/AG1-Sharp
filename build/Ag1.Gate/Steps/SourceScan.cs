using System.Globalization;
using System.Text.RegularExpressions;

namespace Ag1.Gate.Steps;

/// <summary>
/// The text scan of design spec §10.1 and P1.10: file and type length limits, no regions, no unfinished-work
/// markers, no skipped tests, one public type per file outside the contracts assembly, and no partial type
/// except where a source generator needs one: one the file names, or, in a XAML code-behind file, the XAML compiler
/// (revision 71). Method length is enforced at build time by analyzer MA0051.
/// </summary>
internal static partial class SourceScan
{
    public const int MaxFileLines = 600;
    public const int MaxTypeLines = 400;

    private static readonly string[] SourceRoots = ["src", "tests", "build"];
    private static readonly string[] ProjectFilePatterns = ["*.csproj", "*.props", "*.targets", "*.yml"];

    // Written in two halves so that this file does not contain the markers it looks for.
    private static readonly string[] UnfinishedMarkers = ["TO" + "DO", "HA" + "CK", "NotImplemented" + "Exception"];
    private static readonly string[] GeneratorHints = ["JsonSerializerContext", "[LoggerMessage", "[GeneratedRegex", "[LibraryImport", "[ObservableProperty"];

    /// <summary>Returns one line per violation; empty when the tree is clean.</summary>
    public static IReadOnlyList<string> Run(string repositoryRoot)
    {
        var violations = new List<string>();
        foreach (string file in CodeFiles(repositoryRoot))
        {
            string relative = Path.GetRelativePath(repositoryRoot, file).Replace('\\', '/');
            ScanCodeFile(relative, File.ReadAllText(file), violations);
        }

        foreach (string file in ProjectFiles(repositoryRoot))
        {
            string text = File.ReadAllText(file);
            foreach (string marker in UnfinishedMarkers.Where(marker => text.Contains(marker, StringComparison.Ordinal)))
            {
                violations.Add($"{Path.GetRelativePath(repositoryRoot, file).Replace('\\', '/')}: contains '{marker}'");
            }
        }

        return violations;
    }

    /// <summary>Checks one C# file; <paramref name="relativePath"/> uses forward slashes.</summary>
    public static void ScanCodeFile(string relativePath, string text, List<string> violations)
    {
        string[] lines = text.Split('\n');
        int lineCount = text.EndsWith('\n') ? lines.Length - 1 : lines.Length;
        if (lineCount > MaxFileLines)
        {
            violations.Add(string.Create(CultureInfo.InvariantCulture, $"{relativePath}: {lineCount} lines (limit {MaxFileLines})"));
        }

        foreach (string marker in UnfinishedMarkers.Where(marker => text.Contains(marker, StringComparison.Ordinal)))
        {
            violations.Add($"{relativePath}: contains '{marker}'");
        }

        string code = CodeText.BlankCommentsAndLiterals(text);
        if (code.Contains("#region", StringComparison.Ordinal))
        {
            violations.Add($"{relativePath}: uses #region");
        }

        if (relativePath.StartsWith("tests/", StringComparison.Ordinal) && SkippedTest().IsMatch(code))
        {
            violations.Add($"{relativePath}: skips a test");
        }

        if (PartialType().IsMatch(code) && !GeneratorHints.Any(hint => text.Contains(hint, StringComparison.Ordinal)) && !IsXamlCodeBehind(relativePath, code))
        {
            violations.Add($"{relativePath}: has a partial type without a source generator");
        }

        ScanTypes(relativePath, code, violations);
    }

    /// <summary>A XAML page's code-behind: the XAML compiler writes the other half of its type, with <c>InitializeComponent</c>.</summary>
    private static bool IsXamlCodeBehind(string relativePath, string code) =>
        relativePath.EndsWith(".xaml.cs", StringComparison.Ordinal) && code.Contains("InitializeComponent();", StringComparison.Ordinal);

    private static void ScanTypes(string relativePath, string code, List<string> violations)
    {
        int publicTopLevelTypes = 0;
        foreach (Match declaration in TypeDeclaration().Matches(code))
        {
            int open = code.IndexOf('{', declaration.Index + declaration.Length - 1);
            int close = CodeText.MatchingBrace(code, open);
            if (close < 0)
            {
                continue;
            }

            int length = CodeText.LineOf(code, close) - CodeText.LineOf(code, declaration.Index) + 1;
            string name = declaration.Groups["name"].Value;
            if (length > MaxTypeLines)
            {
                violations.Add(string.Create(CultureInfo.InvariantCulture, $"{relativePath}: type {name} is {length} lines (limit {MaxTypeLines})"));
            }

            if (CodeText.BraceDepthAt(code, declaration.Index) == 0 && declaration.Value.Contains("public", StringComparison.Ordinal))
            {
                publicTopLevelTypes++;
            }
        }

        // Records without a body (positional records) are also top-level public types.
        publicTopLevelTypes += BodilessPublicRecord().Matches(code).Count(match => CodeText.BraceDepthAt(code, match.Index) == 0);
        bool closedFamilies = relativePath.StartsWith("src/Ag1.Contracts/", StringComparison.Ordinal);
        if (publicTopLevelTypes > 1 && !closedFamilies)
        {
            violations.Add(string.Create(CultureInfo.InvariantCulture, $"{relativePath}: {publicTopLevelTypes} public types in one file"));
        }
    }

    // The analyzer canary exists to break rules (step G4 requires it to fail), so it is not held to these.
    private static IEnumerable<string> CodeFiles(string repositoryRoot) =>
        SourceRoots
            .SelectMany(root => Enumerate(Path.Combine(repositoryRoot, root), "*.cs"))
            .Where(static file => !file.Contains(Path.DirectorySeparatorChar + "Ag1.AnalyzerCanary" + Path.DirectorySeparatorChar, StringComparison.Ordinal));

    private static IEnumerable<string> ProjectFiles(string repositoryRoot) =>
        ProjectFilePatterns.SelectMany(pattern => SourceRoots
            .Select(root => Path.Combine(repositoryRoot, root))
            .Append(Path.Combine(repositoryRoot, ".github"))
            .SelectMany(directory => Enumerate(directory, pattern)))
        .Concat(Directory.EnumerateFiles(repositoryRoot, "*.props"))
        .Concat(Directory.EnumerateFiles(repositoryRoot, "*.targets"));

    private static IEnumerable<string> Enumerate(string directory, string pattern) =>
        Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories).Where(static file => !IsBuildOutput(file))
            : [];

    private static bool IsBuildOutput(string file) =>
        file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    [GeneratedRegex(@"\b(?:(?:public|internal|private|protected|static|sealed|abstract|readonly|partial|file|ref)\s+)*(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)[^;{]*\{", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 5_000)]
    private static partial Regex TypeDeclaration();

    [GeneratedRegex(@"\bpublic\s+(?:(?:sealed|abstract|readonly)\s+)*record(?:\s+(?:class|struct))?\s+[A-Za-z_][A-Za-z0-9_]*[^;{]*;", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 5_000)]
    private static partial Regex BodilessPublicRecord();

    [GeneratedRegex(@"\bpartial\s+(?:class|struct|interface|record)\b", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 5_000)]
    private static partial Regex PartialType();

    [GeneratedRegex(@"\bSkip\s*=", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 5_000)]
    private static partial Regex SkippedTest();
}
