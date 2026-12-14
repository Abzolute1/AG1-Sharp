using System.Text.RegularExpressions;

namespace Ag1.Gate.Steps;

/// <summary>
/// P8.4 contract 7, documentation truthfulness (plan revision 128, design notes H7): the command lines and
/// repository paths a document quotes. A command line is a code span or a line of a fenced block that starts with <c>ag1s </c>;
/// its command is its leading lower-case words, each of which must be listed under its parent's <c>Commands:</c> in the
/// client's own help, the rest being arguments where the parent lists none. A path is a code span under a repository folder.
/// </summary>
internal static partial class DocumentationCheck
{
    /// <summary>The documents checked, from the repository root.</summary>
    public static IReadOnlyList<string> Documents { get; } = ["README.md", "docs/user-guide.md"];

    /// <summary>The words after <c>ag1s</c> of every command line in <paramref name="markdown"/>, in order, each once.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Commands(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var found = new List<IReadOnlyList<string>>();
        foreach (string candidate in Candidates(markdown))
        {
            string text = candidate.Trim();
            if (!text.StartsWith("ag1s ", StringComparison.Ordinal))
            {
                continue;
            }

            string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1..];
            if (words.Length > 0 && !found.Any(seen => seen.SequenceEqual(words, StringComparer.Ordinal)))
            {
                found.Add(words);
            }
        }

        return found;
    }

    /// <summary>The repository paths <paramref name="markdown"/> quotes in code spans, each once.</summary>
    public static IReadOnlyList<string> Paths(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        return [.. SpanPattern().Matches(markdown).Select(static match => match.Groups["span"].Value).Where(static span => RepositoryPath().IsMatch(span)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The command names a help text lists under <c>Commands:</c>; empty when it lists none.</summary>
    public static IReadOnlySet<string> CommandNames(string help)
    {
        ArgumentNullException.ThrowIfNull(help);
        var names = new HashSet<string>(StringComparer.Ordinal);
        bool inCommands = false;
        foreach (string line in help.Split('\n'))
        {
            if (line.TrimEnd().EndsWith("Commands:", StringComparison.Ordinal))
            {
                inCommands = true;
                continue;
            }

            if (inCommands && CommandLine().Match(line) is { Success: true } command)
            {
                names.Add(command.Groups["name"].Value);
            }
            else if (inCommands && line.Trim().Length > 0 && !line.StartsWith("    ", StringComparison.Ordinal))
            {
                inCommands = false;
            }
        }

        return names;
    }

    /// <summary>
    /// The problems of one command line, asking <paramref name="help"/> for the help of each prefix: a leading lower-case word
    /// that is not listed under its parent's commands, while the parent lists some.
    /// </summary>
    public static async Task<string?> ProblemAsync(IReadOnlyList<string> words, Func<IReadOnlyList<string>, Task<string>> help)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(help);
        var path = new List<string>();
        foreach (string word in words)
        {
            if (!WordPattern().IsMatch(word))
            {
                return null;
            }

            IReadOnlySet<string> listed = CommandNames(await help(path).ConfigureAwait(false));
            if (listed.Count == 0)
            {
                return null;
            }

            if (!listed.Contains(word))
            {
                return $"'ag1s {string.Join(' ', [.. path, word])}': '{word}' is not a command of 'ag1s{(path.Count == 0 ? string.Empty : " " + string.Join(' ', path))}'";
            }

            path.Add(word);
        }

        return null;
    }

    private static IEnumerable<string> Candidates(string markdown)
    {
        bool fenced = false;
        foreach (string line in markdown.Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                fenced = !fenced;
                continue;
            }

            if (fenced)
            {
                yield return StripComment(line);
                continue;
            }

            foreach (Match span in SpanPattern().Matches(line))
            {
                yield return span.Groups["span"].Value;
            }
        }
    }

    private static string StripComment(string line) => line.IndexOf(" #", StringComparison.Ordinal) is int hash and >= 0 ? line[..hash] : line;

    [GeneratedRegex("`(?<span>[^`\n]+)`", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex SpanPattern();

    [GeneratedRegex(@"^(?:src|tests|docs|build|fixtures|\.github)/[A-Za-z0-9._/-]+$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex RepositoryPath();

    [GeneratedRegex(@"^  (?<name>[a-z][a-z-]*)\b", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex CommandLine();

    [GeneratedRegex(@"^[a-z][a-z-]*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex WordPattern();
}
