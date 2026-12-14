using System.Globalization;
using System.Text.RegularExpressions;
using Ag1.Contracts.Events;

namespace Ag1.Kernel.Verification;

/// <summary>
/// Reads the certified results of a failed test run from its whole output (design spec AC-4.13; plan revision 60,
/// design notes B2), or none. Every line the format's <c>failedTest</c> matches names a test that
/// did not pass; the counts come from the last lines that match. The results stand only when the three counts are read,
/// the failed count equals the distinct names, and the results are well formed: 1 to 256 names of 1 to 512 units.
/// Anything else, an expression that times out included, certifies nothing.
/// </summary>
internal static class ResultsReader
{
    private static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>The results <paramref name="output"/> proves under <paramref name="format"/>, or null.</summary>
    public static TestResults? Read(ResultsFormat format, string output)
    {
        try
        {
            Regex failedTest = Compile(format.FailedTest), failed = Compile(format.Failed), total = Compile(format.Total), skipped = Compile(format.Skipped);
            var names = new List<string>();
            int? failedCount = null, totalCount = null, skippedCount = null;
            foreach (string raw in output.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (failedTest.Match(line) is { Success: true } named)
                {
                    names.Add(named.Groups["test"].Value);
                }

                failedCount = Count(failed, line) ?? failedCount;
                totalCount = Count(total, line) ?? totalCount;
                skippedCount = Count(skipped, line) ?? skippedCount;
            }

            string[] distinct = [.. names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            if (failedCount is not { } count || totalCount is not { } all || skippedCount is not { } skip
                || count != names.Count || distinct.Length != names.Count)
            {
                return null;
            }

            var results = new TestResults(all, skip, distinct);
            return results.IsWellFormed() ? results : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static int? Count(Regex pattern, string line) =>
        pattern.Match(line) is { Success: true } match && int.TryParse(match.Groups["count"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int count)
            ? count
            : null;

    private static Regex Compile(string pattern) => new(pattern, RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, PatternTimeout);
}
