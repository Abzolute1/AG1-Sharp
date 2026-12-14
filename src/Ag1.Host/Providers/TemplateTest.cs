using System.Text.RegularExpressions;

namespace Ag1.Host.Providers;

/// <summary>
/// Whether a model's chat template, as its server gave it, takes a word for one of its variables (2026-12-04, D-P8-94): the word must be
/// quoted in the list of the template's own membership test of that variable, <c>reasoning_effort in ('xhigh', 'high', 'low', 'off')</c>
/// or with <c>not in</c>. The word anywhere else (another variable's test, an error message, a comparison) counts for nothing, so a
/// template that does not plainly list it is treated as not taking it. The text is untrusted: it is only matched, never run.
/// </summary>
internal static partial class TemplateTest
{
    /// <summary>The longest template looked at; a longer one is treated as not taking the word.</summary>
    public const int MaxLength = 1024 * 1024;

    /// <summary>The most words <see cref="Words"/> gives, as a server's own list of levels is bounded.</summary>
    public const int MaxWords = 12;

    /// <summary>The longest word <see cref="Words"/> gives.</summary>
    public const int MaxWord = 16;

    /// <summary>Whether <paramref name="template"/>'s test of <paramref name="member"/> lists <paramref name="word"/>, quoted.</summary>
    public static bool Lists(string? template, string member, string word)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(word);
        if (template is null || template.Length > MaxLength)
        {
            return false;
        }

        try
        {
            return QuotedIn(template, member).Any(item => string.Equals(item, word, StringComparison.Ordinal));
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>
    /// The words <paramref name="template"/>'s own tests of <paramref name="member"/> list, quoted (2026-12-10): the union over those
    /// tests in the order first seen, each a lower-case word of at most <see cref="MaxWord"/> letters, distinct, at most
    /// <see cref="MaxWords"/> of them. Empty for no template, one longer than <see cref="MaxLength"/>, or one that takes too long to read.
    /// </summary>
    public static IReadOnlyList<string> Words(string? template, string member)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (template is null || template.Length > MaxLength)
        {
            return [];
        }

        try
        {
            return [.. QuotedIn(template, member)
                .Where(static item => item.Length is > 0 and <= MaxWord && item.All(char.IsAsciiLetterLower))
                .Distinct(StringComparer.Ordinal)
                .Take(MaxWords)];
        }
        catch (RegexMatchTimeoutException)
        {
            return [];
        }
    }

    /// <summary>Every quoted item of every membership test of <paramref name="member"/>, in order, read as it is enumerated.</summary>
    private static IEnumerable<string> QuotedIn(string template, string member) =>
        MembershipTests().Matches(template)
            .Where(test => string.Equals(test.Groups["member"].Value, member, StringComparison.Ordinal))
            .SelectMany(static test => Quoted().Matches(test.Groups["list"].Value))
            .Select(static item => item.Groups["word"].Value);

    /// <summary>A variable, <c>in</c> or <c>not in</c>, and a literal tuple or list of anything but brackets.</summary>
    [GeneratedRegex(@"(?<![\w.])(?<member>[A-Za-z_][A-Za-z0-9_]*)\s+(?:not\s+)?in\s*[(\[](?<list>[^()\[\]]*)[)\]]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MembershipTests();

    /// <summary>One quoted item of a list.</summary>
    [GeneratedRegex(@"(?<q>['""])(?<word>[^'""]*)\k<q>", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Quoted();
}
