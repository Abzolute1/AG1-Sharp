namespace Ag1.Tools.Text;

/// <summary>
/// Matches one name against one component of a pattern, ignoring letter case: <c>*</c> is any characters, <c>?</c> one
/// character, and with classes also <c>[abc]</c>, <c>[a-z]</c>, <c>[!a-z]</c> or <c>[^a-z]</c> one
/// character of a set and <c>\x</c> the character x itself.
/// </summary>
internal static class WildcardName
{
    /// <summary>Whether <paramref name="name"/> matches <paramref name="pattern"/>.</summary>
    public static bool IsMatch(ReadOnlySpan<char> pattern, ReadOnlySpan<char> name, bool classes = true)
    {
        int p = 0;
        int n = 0;
        int star = -1;
        int resume = 0;
        while (n < name.Length)
        {
            if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                resume = n;
            }
            else if (p < pattern.Length && One(pattern, p, name[n], classes) is { } next)
            {
                p = next;
                n++;
            }
            else if (star >= 0)
            {
                p = star + 1;
                n = ++resume;
            }
            else
            {
                return false;
            }
        }

        return pattern[p..].TrimStart('*').IsEmpty;
    }

    /// <summary>Where the pattern goes on when its element at <paramref name="p"/> matches <paramref name="c"/>; null when it does not.</summary>
    private static int? One(ReadOnlySpan<char> pattern, int p, char c, bool classes)
    {
        char wanted = pattern[p];
        if (wanted == '?')
        {
            return p + 1;
        }

        if (classes && wanted == '\\' && p + 1 < pattern.Length)
        {
            return Same(pattern[p + 1], c) ? p + 2 : null;
        }

        if (classes && wanted == '[' && Class(pattern, p, c) is { } after)
        {
            return after.Matched ? after.Next : null;
        }

        return Same(wanted, c) ? p + 1 : null;
    }

    /// <summary>A set at <paramref name="start"/>: where it ends and whether it holds <paramref name="c"/>; null when the bracket opens no set and is itself.</summary>
    private static (int Next, bool Matched)? Class(ReadOnlySpan<char> pattern, int start, char c)
    {
        int at = start + 1;
        bool negated = at < pattern.Length && pattern[at] is '!' or '^';
        if (negated)
        {
            at++;
        }

        bool matched = false;
        bool first = true;
        while (at < pattern.Length && (first || pattern[at] != ']'))
        {
            first = false;
            char low = pattern[at];
            char high = low;
            if (at + 2 < pattern.Length && pattern[at + 1] == '-' && pattern[at + 2] != ']')
            {
                high = pattern[at + 2];
                at += 2;
            }

            at++;
            char folded = char.ToUpperInvariant(c);
            char lower = char.ToLowerInvariant(c);
            matched |= (folded >= char.ToUpperInvariant(low) && folded <= char.ToUpperInvariant(high)) || (lower >= char.ToLowerInvariant(low) && lower <= char.ToLowerInvariant(high));
        }

        return at < pattern.Length ? (at + 1, matched != negated) : null;
    }

    private static bool Same(char left, char right) => char.ToUpperInvariant(left) == char.ToUpperInvariant(right);
}
