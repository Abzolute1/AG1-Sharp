using System.Text.RegularExpressions;
using Ag1.Kernel.Verification;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// Chooses the few lines of a tool result that a stub keeps in view (design spec §7.12.4): by the tool that
/// produced the result where its shape is known, and by keywords otherwise. The choice depends on the result's
/// text alone, so a stub is the same whenever it is made.
/// </summary>
internal static class SalientLines
{
    /// <summary>The most lines a stub keeps.</summary>
    public const int MaxLines = 6;

    /// <summary>The most UTF-16 units of one kept line.</summary>
    public const int MaxLineUnits = 700;

    private const int StrongScore = 12;
    private const int KeptBesideStrong = 7;
    private const int SearchMatches = 3;

    private static readonly string[] Failure = ["error", "fail", "panic", "exception", "fatal"];

    /// <summary>How long one expression of a verifier profile may take on one line; a timeout counts as no match.</summary>
    private static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// The failing-test and diagnostic expressions of every built-in verifier profile (plan revision 55, E2): a stored
    /// <c>check</c> result does not name its verifier, and a stub depends on the stored text alone.
    /// </summary>
    private static readonly Lazy<(Regex[] Tests, Regex[] Diagnostics)> Patterns = new(static () => (
        [.. VerifierCatalog.Profiles.SelectMany(static profile => profile.FailedTests).Select(Compile)],
        [.. VerifierCatalog.Profiles.SelectMany(static profile => profile.Diagnostics).Select(Compile)]));

    private static readonly (int Weight, string[] Markers)[] Classes =
    [
        (12, ["contract", "root cause", "root-cause"]),
        (9, ["obsolete", "deprecated"]),
        (7, ["error", "failed", "failure", "panic", "exception", "fatal"]),
        (4, ["expected", "actual", "required"]),
        (4, ["authoritative", "superseded", "stale"]),
        (2, ["warning"]),
    ];

    /// <summary>The salient lines of <paramref name="text"/>, the result of <paramref name="tool"/>, in their original order.</summary>
    public static IReadOnlyList<string> For(string tool, string text)
    {
        // A file read needs no salient lines. Avoid splitting the whole file just to discard them.
        if (string.Equals(tool, "read", StringComparison.Ordinal))
        {
            return [];
        }

        string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        IEnumerable<string> chosen = tool switch
        {
            "shell" or "job" => Command(lines),
            "grep" or "find" => lines.Take(1 + SearchMatches),
            "check" => Check(lines),
            _ => Scored(lines),
        };
        return [.. chosen.Select(Cut)];
    }

    /// <summary>How the command ended, and the last lines that speak of a failure.</summary>
    private static IEnumerable<string> Command(string[] lines)
    {
        if (lines.Length == 0)
        {
            return [];
        }

        int[] failing = [.. Enumerable.Range(1, lines.Length - 1).Where(at => Failure.Any(marker => lines[at].Contains(marker, StringComparison.OrdinalIgnoreCase)))];
        return [lines[0], .. failing.TakeLast(MaxLines - 1).Select(at => lines[at])];
    }

    /// <summary>
    /// A check's exit status, then each failing test once and the first diagnostic of each file, in order; at most
    /// six lines. When its output names no failing test and no diagnostic, the keyword scorer decides (E2).
    /// </summary>
    private static IEnumerable<string> Check(string[] lines)
    {
        var tests = new HashSet<string>(StringComparer.Ordinal);
        var files = new HashSet<string>(StringComparer.Ordinal);
        List<string> failing = [], diagnostics = [];
        foreach (string line in lines.Skip(1))
        {
            if (Named(Patterns.Value.Tests, line, "test") is { } test)
            {
                if (tests.Add(test))
                {
                    failing.Add(line);
                }
            }
            else if (Named(Patterns.Value.Diagnostics, line, "file") is { } file && files.Add(file))
            {
                diagnostics.Add(line);
            }
        }

        return failing.Count + diagnostics.Count == 0 ? Scored(lines) : [lines[0], .. failing.Concat(diagnostics).Take(MaxLines - 1)];
    }

    /// <summary>The group <paramref name="group"/> of the first expression that matches <paramref name="line"/>; null when none does in its time.</summary>
    internal static string? Named(Regex[] patterns, string line, string group)
    {
        foreach (Regex pattern in patterns)
        {
            try
            {
                Match match = pattern.Match(line);
                if (match.Success && match.Groups[group] is { Success: true, Length: > 0 } named)
                {
                    return named.Value;
                }
            }
            catch (RegexMatchTimeoutException)
            {
                // A line the expression cannot decide in its time is not a match.
            }
        }

        return null;
    }

    private static Regex Compile(string pattern) => new(pattern, RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, PatternTimeout);

    /// <summary>
    /// The keyword scorer: a line scores the weight of every class of marker it contains. Repeated lines count
    /// once. When some line is strong evidence, weak lines are left out; the six best remain, in the order they
    /// stood in.
    /// </summary>
    private static IEnumerable<string> Scored(string[] lines)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        List<(int At, int Score)> scored = [];
        for (int at = 0; at < lines.Length; at++)
        {
            int score = Score(lines[at]);
            if (score > 0 && seen.Add(lines[at]))
            {
                scored.Add((at, score));
            }
        }

        if (scored.Exists(static line => line.Score >= StrongScore))
        {
            scored.RemoveAll(static line => line.Score < KeptBesideStrong);
        }

        return scored
            .OrderByDescending(static line => line.Score)
            .ThenBy(static line => line.At)
            .Take(MaxLines)
            .OrderBy(static line => line.At)
            .Select(line => lines[line.At]);
    }

    private static int Score(string line)
    {
        int score = 0;
        foreach ((int weight, string[] markers) in Classes)
        {
            if (markers.Any(marker => line.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            {
                score += weight;
            }
        }

        return score;
    }

    /// <summary>A line cut to its limit, never between the two halves of one character.</summary>
    private static string Cut(string line)
    {
        if (line.Length <= MaxLineUnits)
        {
            return line;
        }

        int end = char.IsHighSurrogate(line[MaxLineUnits - 1]) ? MaxLineUnits - 1 : MaxLineUnits;
        return line[..end];
    }
}
