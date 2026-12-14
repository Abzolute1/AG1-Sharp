using System.Globalization;
using System.Text;
using Ag1.Tools.Data;

namespace Ag1.Tools.Catalog;

/// <summary>The lines of a <c>grep</c> or <c>find</c> result that say what its walk left out, each with what to do about it (audit T6).</summary>
internal static class CoverageText
{
    /// <summary>Appends the lines for <paramref name="coverage"/>; nothing when the walk left out nothing.</summary>
    public static StringBuilder Append(StringBuilder text, SearchCoverage? coverage)
    {
        if (coverage is null)
        {
            return text;
        }

        if (coverage.Ignored > 0)
        {
            string examples = string.Join(", ", coverage.IgnoredExamples) + (coverage.Ignored > coverage.IgnoredExamples.Count ? ", ..." : string.Empty);
            text.Append(CultureInfo.InvariantCulture, $"ignored: {coverage.Ignored} folders and files left out by .gitignore, .ag1s/ignore and the built-in names ({examples}); set includeIgnored to search them\n");
        }

        foreach (string note in coverage.Notes)
        {
            text.Append("note: ").Append(note).Append('\n');
        }

        return text;
    }
}
