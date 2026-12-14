namespace Ag1.Probe.Run;

/// <summary>One line of a test manifest (P2.9, revision 14, Y6).</summary>
/// <param name="Op"><c>grant</c> or <c>revoke</c>.</param>
/// <param name="Kind">
/// <c>access</c> (an access entry for <paramref name="Sids"/>), <c>folder</c> (a folder the test created) or <c>profile</c> (an
/// AppContainer profile a test grant may create; audit 2026-12-02, C8).
/// </param>
/// <param name="Path">The directory, or for a profile its name.</param>
/// <param name="Sids">The SIDs of an access entry.</param>
/// <param name="Sddl">For a grant of an access entry, the security descriptor before it.</param>
internal sealed record ManifestEntry(string Op, string Kind, string Path, IReadOnlyList<string>? Sids = null, string? Sddl = null)
{
    public const string Grant = "grant";
    public const string Access = "access";
    public const string Folder = "folder";
    public const string Profile = "profile";

    /// <summary>Whether <paramref name="later"/> revokes this grant: the same kind, directory and SIDs.</summary>
    public bool Revokes(ManifestEntry later) =>
        string.Equals(Kind, later.Kind, StringComparison.Ordinal)
        && string.Equals(Path, later.Path, StringComparison.OrdinalIgnoreCase)
        && (Sids ?? []).Order(StringComparer.OrdinalIgnoreCase).SequenceEqual((later.Sids ?? []).Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
}
