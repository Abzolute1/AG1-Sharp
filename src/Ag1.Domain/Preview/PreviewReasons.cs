namespace Ag1.Domain.Preview;

/// <summary>Why the preview refused a request of its page (P9.3 rule 6; plan revision 167): the reasons the journal records.</summary>
public static class PreviewReasons
{
    /// <summary>The address is on this computer or its network: loopback other than the preview's own, private, link-local and the like.</summary>
    public const string PrivateAddress = "PreviewPrivateAddress";

    /// <summary>A public site the access level refuses, or the user said no to.</summary>
    public const string SiteRefused = "PreviewSiteRefused";

    /// <summary>The page tried to leave the preview's own address.</summary>
    public const string NavigationAway = "PreviewNavigationAway";

    /// <summary>Something the preview never does: a download, a new window, a scheme other than http and https.</summary>
    public const string NotAllowed = "PreviewNotAllowed";

    /// <summary>Every reason.</summary>
    public static IReadOnlyList<string> All { get; } = [PrivateAddress, SiteRefused, NavigationAway, NotAllowed];
}
