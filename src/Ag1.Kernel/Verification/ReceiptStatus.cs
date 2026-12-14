using System.Globalization;
using Ag1.Contracts.Events;

namespace Ag1.Kernel.Verification;

/// <summary>
/// What a verifier run showed (P4.4 contract 8; plan revision 40, C4 and R4): <c>TimedOut</c> when the time limit
/// ended it; else <c>Inconclusive</c> when its output was not fully retained; else <c>Failed</c> when it did not exit
/// 0; else, for a test, <c>NoTests</c> when its profile's rule matches the output; else <c>Passed</c>.
/// </summary>
internal static class ReceiptStatus
{
    private const string NoTestFiles = "[no test files]";

    /// <summary>The status, in its order: <paramref name="noTests"/> counts only when nothing earlier decided it.</summary>
    public static VerificationStatus Of(bool timedOut, bool retained, int? exitCode, bool noTests) =>
        timedOut ? VerificationStatus.TimedOut
        : !retained ? VerificationStatus.Inconclusive
        : exitCode != 0 ? VerificationStatus.Failed
        : noTests ? VerificationStatus.NoTests
        : VerificationStatus.Passed;

    /// <summary>Whether <paramref name="profile"/>'s "no tests" rule matches <paramref name="output"/> (R4).</summary>
    public static bool NoTests(VerifierProfile profile, string output) => profile.NoTestsRule switch
    {
        "contains" => profile.NoTestsText is { Length: > 0 } text && output.Contains(text, StringComparison.Ordinal),
        "rust" => RustRanNone(Lines(output)),
        "go" => GoTestedNone(Lines(output)),
        _ => false,
    };

    /// <summary>Rust: a <c>running 0 tests</c> line and no <c>running N tests</c> line with N above 0.</summary>
    private static bool RustRanNone(IReadOnlyList<string> lines)
    {
        bool none = false;
        foreach (string line in lines)
        {
            if (Running(line) is { } count)
            {
                if (count > 0)
                {
                    return false;
                }

                none = true;
            }
        }

        return none;
    }

    /// <summary>The count of a line <c>running N test</c> or <c>running N tests</c>; null for any other line.</summary>
    private static long? Running(string line)
    {
        const string Prefix = "running ";
        string trimmed = line.Trim();
        if (!trimmed.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        string rest = trimmed[Prefix.Length..];
        string? number = rest.EndsWith(" tests", StringComparison.Ordinal) ? rest[..^" tests".Length]
            : rest.EndsWith(" test", StringComparison.Ordinal) ? rest[..^" test".Length]
            : null;
        return number is { Length: > 0 } && number.All(char.IsAsciiDigit) && long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out long count) ? count : null;
    }

    /// <summary>Go: package lines, every one of them <c>[no test files]</c>, and no line that starts with <c>ok</c> or <c>FAIL</c>.</summary>
    private static bool GoTestedNone(IReadOnlyList<string> lines)
    {
        bool package = false;
        foreach (string line in lines)
        {
            if (Starts(line, "ok") || Starts(line, "FAIL"))
            {
                return false;
            }

            if (line.StartsWith('?'))
            {
                if (!line.Contains(NoTestFiles, StringComparison.Ordinal))
                {
                    return false;
                }

                package = true;
            }
        }

        return package;
    }

    /// <summary>Whether <paramref name="line"/> is the word <paramref name="word"/>, alone or before white space.</summary>
    private static bool Starts(string line, string word) =>
        line.StartsWith(word, StringComparison.Ordinal) && (line.Length == word.Length || char.IsWhiteSpace(line[word.Length]));

    /// <summary>The output's lines; a line's carriage return is white space to both rules.</summary>
    private static string[] Lines(string output) => output.Split('\n');
}
