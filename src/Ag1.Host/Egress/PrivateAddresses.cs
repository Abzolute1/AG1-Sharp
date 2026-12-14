using System.Net;
using System.Net.Sockets;

namespace Ag1.Host.Egress;

/// <summary>
/// The addresses of the owner's own network (audit 2026-12-02, P1), where a private provider profile's endpoint may be: the private
/// IPv4 ranges of RFC 1918, the shared range of RFC 6598 that tailnets use, and IPv6 unique local addresses. Link-local addresses are
/// not among them: <c>169.254.169.254</c> is the metadata service of every cloud. Only a profile the owner stored is ever judged
/// by this; tools never are.
/// </summary>
internal static class PrivateAddresses
{
    /// <summary>Whether <paramref name="address"/> is in one of the owner's network's ranges; an IPv4-mapped IPv6 address as its IPv4 one.</summary>
    public static bool IsPrivate(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        byte[] bytes = address.GetAddressBytes();
        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => bytes[0] == 10
                || (bytes[0] == 172 && (bytes[1] & 0xF0) == 16)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 100 && (bytes[1] & 0xC0) == 64),
            AddressFamily.InterNetworkV6 => (bytes[0] & 0xFE) == 0xFC,
            _ => false,
        };
    }
}
