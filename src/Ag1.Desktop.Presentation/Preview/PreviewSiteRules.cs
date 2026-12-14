using System.Net;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Policy;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The refusals of the preview's network record (plan revision 168) that hold in every level and need no lookup: an address written out
/// that is not public, and anything but https. The pane answers them at once, while the request waits in the browser, as the Host would;
/// every name and every public address is still put to the Host, which looks names up and knows the chat's level and taint.
/// </summary>
public static class PreviewSiteRules
{
    /// <summary>The refusal of <paramref name="location"/> that needs no lookup; null when the Host decides.</summary>
    public static PreviewSiteResultBody? Settled(string location)
    {
        if (!Uri.TryCreate(location, UriKind.Absolute, out Uri? address) || address.Scheme is not ("http" or "https"))
        {
            return new PreviewSiteResultBody(false, PreviewReasons.NotAllowed);
        }

        if (address.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6
            && IPAddress.TryParse(address.Host.Trim('[', ']'), out IPAddress? literal)
            && !EgressAddressRules.IsPublic(literal.GetAddressBytes()))
        {
            return new PreviewSiteResultBody(false, PreviewReasons.PrivateAddress, literal.ToString());
        }

        return string.Equals(address.Scheme, "https", StringComparison.Ordinal) ? null : new PreviewSiteResultBody(false, PreviewReasons.NotAllowed);
    }
}
