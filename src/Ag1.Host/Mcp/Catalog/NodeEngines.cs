using System.Globalization;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// The npm <c>engines.node</c> range forms AG1 needs to admit an npm MCP package before it is registered. It deliberately
/// evaluates package metadata only: no code from the package is run while this check is made.
/// </summary>
internal static class NodeEngines
{
    /// <summary>Whether an npm engine range is syntactically safe for AG1 to use.</summary>
    public static bool IsValid(string range, out string? refusal)
    {
        refusal = null;
        if (string.IsNullOrWhiteSpace(range))
        {
            return true;
        }

        string[] alternatives = range.Split("||", StringSplitOptions.TrimEntries);
        if (alternatives.Length == 0 || alternatives.Any(static alternative => alternative.Length == 0))
        {
            refusal = "its engines.node range is malformed";
            return false;
        }

        foreach (string alternative in alternatives)
        {
            _ = TrySatisfiesAll(alternative, new Version(0, 0, 0), out refusal);
            if (refusal is not null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether <paramref name="version"/> satisfies the npm engine <paramref name="range"/>.</summary>
    public static bool Satisfies(string range, Version version, out string? refusal)
    {
        if (!IsValid(range, out refusal))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(range))
        {
            return true;
        }

        string[] alternatives = range.Split("||", StringSplitOptions.TrimEntries);
        foreach (string alternative in alternatives)
        {
            if (!TrySatisfiesAll(alternative, version, out _))
            {
                continue;
            }

            refusal = null;
            return true;
        }

        return false;
    }

    private static bool TrySatisfiesAll(string clause, Version version, out string? refusal)
    {
        refusal = null;
        int hyphen = clause.IndexOf(" - ", StringComparison.Ordinal);
        if (hyphen >= 0)
        {
            if (clause.IndexOf(" - ", hyphen + 3, StringComparison.Ordinal) >= 0
                || !TryPartial(clause[..hyphen], out Partial lower)
                || !TryPartial(clause[(hyphen + 3)..], out Partial upper))
            {
                refusal = "its engines.node range is malformed";
                return false;
            }

            return AtLeast(version, lower.Lower()) && BeforeOrAt(version, upper);
        }

        string[] comparators = clause.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (comparators.Length == 0)
        {
            refusal = "its engines.node range is malformed";
            return false;
        }

        foreach (string comparator in comparators)
        {
            if (!TryComparator(comparator, version, out bool matches))
            {
                refusal = "its engines.node range is malformed";
                return false;
            }

            if (!matches)
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryComparator(string text, Version version, out bool matches)
    {
        matches = false;
        if (text is "*" or "x" or "X")
        {
            matches = true;
            return true;
        }

        string operatorText = string.Empty;
        if (text.StartsWith(">=", StringComparison.Ordinal) || text.StartsWith("<=", StringComparison.Ordinal))
        {
            operatorText = text[..2];
            text = text[2..];
        }
        else if (text.Length > 0 && text[0] is '>' or '<' or '=' or '^' or '~')
        {
            operatorText = text[..1];
            text = text[1..];
        }

        if (!TryPartial(text, out Partial partial))
        {
            return false;
        }

        Version lower = partial.Lower();
        matches = operatorText switch
        {
            "^" => AtLeast(version, lower) && version < partial.CaretCeiling(),
            "~" => AtLeast(version, lower) && version < partial.TildeCeiling(),
            ">=" => AtLeast(version, lower),
            ">" => partial.IsExact ? version > lower : version >= partial.Ceiling(),
            "<" => version < lower,
            "<=" => partial.IsExact ? version <= lower : version < partial.Ceiling(),
            "=" or "" => partial.IsExact ? version == lower : AtLeast(version, lower) && version < partial.Ceiling(),
            _ => false,
        };
        return operatorText is "" or "=" or "^" or "~" or ">=" or ">" or "<" or "<=";
    }

    private static bool AtLeast(Version actual, Version lower) => actual >= lower;

    private static bool BeforeOrAt(Version actual, Partial upper) => upper.IsExact ? actual <= upper.Lower() : actual < upper.Ceiling();

    private static bool TryPartial(string text, out Partial partial)
    {
        partial = null!;
        text = text.Trim();
        if (text.StartsWith('v'))
        {
            text = text[1..];
        }

        int prerelease = text.IndexOf('-');
        if (prerelease >= 0)
        {
            text = text[..prerelease];
        }

        string[] pieces = text.Split('.', StringSplitOptions.None);
        if (pieces.Length is < 1 or > 3)
        {
            return false;
        }

        int[] numbers = [0, 0, 0];
        int specified = 0;
        for (int at = 0; at < pieces.Length; at++)
        {
            string piece = pieces[at];
            if (piece is "*" or "x" or "X")
            {
                if (pieces[(at + 1)..].Any(static later => later is not "*" and not "x" and not "X"))
                {
                    return false;
                }

                break;
            }

            if (!int.TryParse(piece, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < 0)
            {
                return false;
            }

            numbers[at] = number;
            specified++;
        }

        if (specified == 0)
        {
            return false;
        }

        partial = new Partial(numbers[0], numbers[1], numbers[2], specified);
        return true;
    }

    private sealed record Partial(int Major, int Minor, int Patch, int Specified)
    {
        public bool IsExact => Specified == 3;

        public Version Lower() => new(Major, Minor, Patch);

        public Version Ceiling() => Specified switch
        {
            1 => new Version(Major + 1, 0, 0),
            2 => new Version(Major, Minor + 1, 0),
            _ => new Version(Major, Minor, Patch + 1),
        };

        public Version TildeCeiling() => Specified == 1 ? new Version(Major + 1, 0, 0) : new Version(Major, Minor + 1, 0);

        public Version CaretCeiling() => Major > 0
            ? new Version(Major + 1, 0, 0)
            : Minor > 0
                ? new Version(0, Minor + 1, 0)
                : Specified == 1
                    ? new Version(1, 0, 0)
                    : Specified == 2
                        ? new Version(0, 1, 0)
                        : new Version(0, 0, Patch + 1);
    }
}
