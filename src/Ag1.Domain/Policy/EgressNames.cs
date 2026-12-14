namespace Ag1.Domain.Policy;

/// <summary>
/// The host-form rule of Host-mediated egress (design spec §7.6, destination rule 2): the Host resolves a
/// name only when it is a fully qualified DNS name that the public Internet would know. Windows asks the local
/// network about a name of one label and about a name under <c>local</c>; a name that is refused here is never
/// asked about at all.
/// </summary>
public static class EgressNames
{
    /// <summary>The longest name.</summary>
    public const int MaxLength = 253;

    /// <summary>The longest label.</summary>
    public const int MaxLabelLength = 63;

    // Names that are reserved for use inside a machine or a site, by their last label.
    private static readonly string[] ReservedLastLabels = ["localhost", "local", "internal", "test", "invalid", "onion"];

    /// <summary>
    /// Whether <paramref name="host"/> is a public name: at least two labels of letters, digits and hyphens, none
    /// beginning or ending with a hyphen, the last not all digits, and not a name reserved for local use.
    /// </summary>
    public static bool IsPublic(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.Length is 0 or > MaxLength)
        {
            return false;
        }

        string[] labels = host.Split('.');
        if (labels.Length < 2 || !labels.All(IsLabel))
        {
            return false;
        }

        string last = labels[^1];
        if (last.All(char.IsAsciiDigit) || ReservedLastLabels.Contains(last, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        // home.arpa and everything under it is a home network's own.
        return !(string.Equals(last, "arpa", StringComparison.OrdinalIgnoreCase) && string.Equals(labels[^2], "home", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsLabel(string label) =>
        label.Length is > 0 and <= MaxLabelLength
        && label[0] != '-'
        && label[^1] != '-'
        && label.All(static c => char.IsAsciiLetterOrDigit(c) || c == '-');
}
