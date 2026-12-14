using System.Text.RegularExpressions;
using Ag1.Domain.Errors;

namespace Ag1.Tools.Text;

/// <summary>
/// The pattern of the <c>grep</c> tool: a .NET regular expression tried against one line at a time, with a
/// two-second limit on every attempt (design spec P3.4 contract 8). A pattern that backtracks without end
/// stops there instead of holding the tool host.
/// </summary>
public sealed class LineMatcher
{
    /// <summary>The longest one match attempt may take.</summary>
    public static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

    private readonly Regex _regex;

    private LineMatcher(Regex regex) => _regex = regex;

    /// <summary>Compiles <paramref name="pattern"/>.</summary>
    /// <exception cref="ToolException"><see cref="ErrorCodes.ToolArgumentsInvalid"/>: the pattern is not a regular expression.</exception>
    public static LineMatcher Create(string pattern, bool ignoreCase) => Create(pattern, ignoreCase, MatchTimeout);

    /// <summary>Whether <paramref name="line"/> contains a match.</summary>
    /// <exception cref="ToolException"><see cref="ErrorCodes.RegexTimedOut"/>: the attempt took longer than the limit.</exception>
    public bool IsMatch(string line)
    {
        try
        {
            return _regex.IsMatch(line);
        }
        catch (RegexMatchTimeoutException timeout)
        {
            throw new ToolException(ErrorCodes.RegexTimedOut, "The pattern took longer than 2 s to match one line and the search was stopped; simplify it, for example remove nested quantifiers such as (a+)+.", timeout);
        }
    }

    internal static LineMatcher Create(string pattern, bool ignoreCase, TimeSpan timeout)
    {
        RegexOptions options = RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
        try
        {
            return new LineMatcher(new Regex(pattern, options, timeout));
        }
        catch (ArgumentException invalid)
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"The pattern is not a regular expression: {invalid.Message}", invalid);
        }
    }
}
