using System.Globalization;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Tools.Arguments;

namespace Ag1.Tools.Text;

/// <summary>
/// Applies the replacements of the <c>edit</c> tool (design spec P3.4 contract 8). A replacement is made
/// only where the old text occurs exactly; nothing is guessed. When it does not occur, up to three places that
/// equal it once whitespace is ignored are reported as advice, or else the nearest lines of the file and what
/// differs (2026-12-11), and nothing is changed.
/// </summary>
/// <remarks>
/// The tools show a file's lines without their line endings, so a model cannot know whether a file ends its
/// lines with a line feed or with a carriage return and a line feed. Both texts of an edit are therefore read as
/// written with line feeds, and the result keeps every line's own ending, line by line in a file that mixes the two;
/// the new lines take the ending of the lines they replace (audit T7, <see cref="EndedText"/>). For the same reason
/// an old text that ends with a line break matches the last line of a file that has none after it.
/// </remarks>
public static class EditEngine
{
    private const int MaxCandidates = 3;
    private const int MaxCandidateBytes = 2 * 1024;

    /// <summary>The most edits that are shown their nearest lines in one refusal.</summary>
    private const int MaxNearest = 3;

    private const string NotFound = "the old text does not occur in the file";

    /// <summary>
    /// Applies <paramref name="edits"/> in order, each to the result of the one before. All or nothing: when one cannot apply, none is
    /// made, but every edit is still checked (one that cannot apply is left out of the text the next ones meet), so that the refusal
    /// says of each whether it would apply and, of each that would not, why (2026-12-11).
    /// </summary>
    public static EditOutcome Apply(string text, IReadOnlyList<EditStep> edits)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(edits);
        var working = EndedText.Parse(text);
        int replacements = 0;
        var checks = new List<EditCheck>(edits.Count);
        (int Index, ErrorCode Code, string Problem, IReadOnlyList<EditCandidate> Candidates)? first = null;
        int nearestShown = 0;
        for (int index = 0; index < edits.Count; index++)
        {
            string oldText = EndedText.Normalize(edits[index].OldText);
            string newText = EndedText.Normalize(edits[index].NewText);
            int occurrences = Count(working.Text, oldText);
            if (occurrences == 0 && WithoutFinalBreak(working.Text, oldText) is { } bare)
            {
                // Read shows lines without their endings, so a model cannot see that the last line has none: an old text that ends
                // with a line break, found once at the very end of a file without one, is that place (2026-12-11).
                (oldText, newText, occurrences) = (bare, newText.EndsWith('\n') ? newText[..^1] : newText, 1);
            }

            if (occurrences == 0)
            {
                List<EditCandidate> candidates = Candidates(working.Text, oldText);
                (int line, string? nearest, string? differs) = nearestShown < MaxNearest ? EditNearest.Find(working.Text, oldText) : (0, null, null);
                nearestShown += nearest is null ? 0 : 1;
                checks.Add(new EditCheck(index, line, NotFound, candidates.Count > 0 ? null : nearest, differs));
                first ??= (index, ErrorCodes.EditNoMatch, NotFound, candidates);
                continue;
            }

            if (occurrences > 1 && edits[index].ReplaceAll != true)
            {
                string problem = string.Create(CultureInfo.InvariantCulture, $"the old text occurs {occurrences} times; give more of the surrounding text or set replaceAll");
                int[] starts = [.. Starts(working.Text, oldText).Take(MaxCandidates)];
                string lines = string.Join(", ", starts.Select(static line => line.ToString(CultureInfo.InvariantCulture)));
                string where = string.Create(CultureInfo.InvariantCulture, $"the old text occurs {occurrences} times (from lines {lines}{(occurrences > MaxCandidates ? ", …" : string.Empty)}); give more of the surrounding text or set replaceAll");
                checks.Add(new EditCheck(index, starts[0], where));
                first ??= (index, ErrorCodes.EditAmbiguous, problem, []);
                continue;
            }

            checks.Add(new EditCheck(index, Starts(working.Text, oldText).First()));
            working.Replace(oldText, newText, edits[index].NewText.Contains("\r\n", StringComparison.Ordinal));
            replacements += occurrences;
        }

        if (first is { } failed)
        {
            return Failed(text, failed.Index, failed.Code, failed.Problem, failed.Candidates, checks);
        }

        string result = working.Render();
        return string.Equals(result, text, StringComparison.Ordinal)
            ? Failed(text, -1, ErrorCodes.EditNoChange, "the edits leave the file as it is", [], checks)
            : new EditOutcome(result, replacements, Failure: null, FailedEdit: -1, [], checks);
    }

    private static EditOutcome Failed(string text, int index, ErrorCode code, string problem, IReadOnlyList<EditCandidate> candidates, IReadOnlyList<EditCheck> checks)
    {
        string message = index < 0 ? $"Nothing was changed: {problem}." : string.Create(CultureInfo.InvariantCulture, $"Edit {index} cannot be applied: {problem}. Nothing was changed.");
        return new EditOutcome(text, 0, new ToolFailure(code.Value, code.Class, message), index, candidates, checks);
    }

    /// <summary>
    /// <paramref name="oldText"/> without its final line feed, when it ends with one, the file does not, and the rest occurs exactly
    /// once and at the file's very end; null otherwise.
    /// </summary>
    private static string? WithoutFinalBreak(string text, string oldText)
    {
        if (oldText.Length < 2 || !oldText.EndsWith('\n') || text.EndsWith('\n'))
        {
            return null;
        }

        string bare = oldText[..^1];
        return text.EndsWith(bare, StringComparison.Ordinal) && Count(text, bare) == 1 ? bare : null;
    }

    /// <summary>The line, from 1, at which each occurrence of <paramref name="sought"/> starts.</summary>
    private static IEnumerable<int> Starts(string text, string sought)
    {
        int line = 1;
        int counted = 0;
        for (int at = text.IndexOf(sought, StringComparison.Ordinal); at >= 0; at = text.IndexOf(sought, at + sought.Length, StringComparison.Ordinal))
        {
            line += text.AsSpan(counted, at - counted).Count('\n');
            counted = at;
            yield return line;
        }
    }

    private static int Count(string text, string sought)
    {
        int count = 0;
        for (int at = text.IndexOf(sought, StringComparison.Ordinal); at >= 0; at = text.IndexOf(sought, at + sought.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static List<EditCandidate> Candidates(string text, string sought)
    {
        string[] wanted = [.. sought.Split('\n').Select(Squash).SkipWhile(static line => line.Length == 0)];
        wanted = [.. wanted.Reverse().SkipWhile(static line => line.Length == 0).Reverse()];
        var candidates = new List<EditCandidate>();
        if (wanted.Length == 0)
        {
            return candidates;
        }

        string[] lines = text.Split('\n');
        string[] squashed = [.. lines.Select(Squash)];
        for (int start = 0; start + wanted.Length <= lines.Length && candidates.Count < MaxCandidates; start++)
        {
            if (squashed.AsSpan(start, wanted.Length).SequenceEqual(wanted))
            {
                string found = string.Join('\n', lines.AsSpan(start, wanted.Length).ToArray());
                candidates.Add(new EditCandidate(start + 1, TextFile.Prefix(found, MaxCandidateBytes)));
            }
        }

        return candidates;
    }

    private static string Squash(string line) => string.Concat(line.Where(static c => !char.IsWhiteSpace(c)));
}
