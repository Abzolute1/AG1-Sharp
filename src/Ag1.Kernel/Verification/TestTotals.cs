using System.Globalization;
using System.Text.RegularExpressions;

namespace Ag1.Kernel.Verification;

/// <summary>
/// How many tests a run of a built-in test profile ran (audit of 2026-12-02, G2): the sum of the group <c>count</c> of
/// every match of the profile's <c>totals</c> expressions over the whole output, the tests that passed and those that
/// failed (a runner that reports per test binary reports several lines, and they add up). A skipped test is not a test
/// that ran. Null when the profile has no such expressions or the output matches none, or an expression times out:
/// then nothing is compared, as nothing is known.
/// </summary>
internal static class TestTotals
{
    private static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>The tests the run whose output is <paramref name="output"/> ran under <paramref name="patterns"/>, or null.</summary>
    public static long? Of(IReadOnlyList<string> patterns, string output)
    {
        if (patterns.Count == 0)
        {
            return null;
        }

        try
        {
            Regex[] compiled = [.. patterns.Select(static pattern => new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, PatternTimeout))];
            long total = 0;
            bool found = false;
            foreach (string raw in output.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                foreach (Match match in compiled.SelectMany(pattern => pattern.Matches(line)))
                {
                    if (long.TryParse(match.Groups["count"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long count))
                    {
                        total += count;
                        found = true;
                    }
                }
            }

            return found ? total : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>The <c>totals</c> expressions of the built-in profile <paramref name="profileId"/>; none for any other.</summary>
    public static IReadOnlyList<string> PatternsOf(string profileId) =>
        VerifierCatalog.Profiles.FirstOrDefault(profile => string.Equals(profile.Id, profileId, StringComparison.Ordinal))?.Totals ?? [];
}
