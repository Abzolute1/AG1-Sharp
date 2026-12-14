namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// What one containment tier lets a process acting for the model read, write and reach (P6.4 contract 3; plan revision 85, C30):
/// fixed text of what the Host and Windows enforce (design spec §7.8 and SI-01, revision 7's egress), not a summary of policy.
/// </summary>
/// <param name="Tier">The tier, for example <c>T2 Write</c>.</param>
/// <param name="Reads">What it can read.</param>
/// <param name="Writes">What it can write.</param>
/// <param name="Reaches">What else it can reach.</param>
public sealed record TierLine(string Tier, string Reads, string Writes, string Reaches)
{
    /// <summary>The four tiers, in order.</summary>
    public static IReadOnlyList<TierLine> All { get; } =
    [
        new("T1 Read only", "the workspace, the granted toolchain folders", "its session's own folder", "no network, no other folder of yours"),
        new("T2 Write", "the workspace, the granted toolchain folders", "the workspace and its session's folder", "no network, no other folder of yours"),
        new("T3 Web", "as T2", "as T2", "the web only through the background service (web_search, web_fetch), never a socket of its own"),
        new("T4 Outside containment", "everything your Windows account can read", "everything your Windows account can write", "everything you can reach; always asked, never allowed by a rule"),
    ];

    /// <summary>What it can read, labelled.</summary>
    public string ReadsLine => "Reads: " + Reads;

    /// <summary>What it can write, labelled.</summary>
    public string WritesLine => "Writes: " + Writes;

    /// <summary>What else it can reach, labelled.</summary>
    public string ReachesLine => "Reaches: " + Reaches;

    /// <summary>What a screen reader says for the line.</summary>
    public string AccessibleName => $"{Tier}: reads {Reads}; writes {Writes}; reaches {Reaches}";
}
