using System.Net;

namespace Ag1.Domain.Tests.Probe;

/// <summary>
/// The table of design spec §7.6, "Host-mediated egress", destination rule 3, written out a second time and
/// in another form: every refused range by its first and its last address. It is the oracle of probe E3 and
/// shares nothing with the code it judges but the notation of the range in the first column.
/// </summary>
internal static class EgressTable
{
    /// <summary>The refused ranges: IPv4 first, each family in the plan's order.</summary>
    public static IReadOnlyList<Range> Ranges { get; } =
    [
        Of("0.0.0.0/8", "0.0.0.0", "0.255.255.255"),
        Of("10.0.0.0/8", "10.0.0.0", "10.255.255.255"),
        Of("100.64.0.0/10", "100.64.0.0", "100.127.255.255"),
        Of("127.0.0.0/8", "127.0.0.0", "127.255.255.255"),
        Of("169.254.0.0/16", "169.254.0.0", "169.254.255.255"),
        Of("172.16.0.0/12", "172.16.0.0", "172.31.255.255"),
        Of("192.0.0.0/24", "192.0.0.0", "192.0.0.255"),
        Of("192.0.2.0/24", "192.0.2.0", "192.0.2.255"),
        Of("192.88.99.0/24", "192.88.99.0", "192.88.99.255"),
        Of("192.168.0.0/16", "192.168.0.0", "192.168.255.255"),
        Of("198.18.0.0/15", "198.18.0.0", "198.19.255.255"),
        Of("198.51.100.0/24", "198.51.100.0", "198.51.100.255"),
        Of("203.0.113.0/24", "203.0.113.0", "203.0.113.255"),
        Of("224.0.0.0/4", "224.0.0.0", "239.255.255.255"),
        Of("240.0.0.0/4", "240.0.0.0", "255.255.255.255"),
        Of("::/128", "::", "::"),
        Of("::1/128", "::1", "::1"),
        Of("::ffff:0:0/96", "::ffff:0.0.0.0", "::ffff:255.255.255.255"),
        Of("64:ff9b::/96", "64:ff9b::", "64:ff9b::ffff:ffff"),
        Of("2001::/23", "2001::", "2001:1ff:ffff:ffff:ffff:ffff:ffff:ffff"),
        Of("2001:db8::/32", "2001:db8::", "2001:db8:ffff:ffff:ffff:ffff:ffff:ffff"),
        Of("2002::/16", "2002::", "2002:ffff:ffff:ffff:ffff:ffff:ffff:ffff"),
        Of("3fff::/20", "3fff::", "3fff:fff:ffff:ffff:ffff:ffff:ffff:ffff"),
        Of("fc00::/7", "fc00::", "fdff:ffff:ffff:ffff:ffff:ffff:ffff:ffff"),
        Of("fe80::/10", "fe80::", "febf:ffff:ffff:ffff:ffff:ffff:ffff:ffff"),
        Of("fec0::/10", "fec0::", "feff:ffff:ffff:ffff:ffff:ffff:ffff:ffff"),
        Of("ff00::/8", "ff00::", "ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff"),
        Of("::/3", "::", "1fff:ffff:ffff:ffff:ffff:ffff:ffff:ffff"),
        Of("4000::/2", "4000::", "7fff:ffff:ffff:ffff:ffff:ffff:ffff:ffff"),
        Of("8000::/1", "8000::", "ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff"),
    ];

    /// <summary>
    /// The first range of the table that holds <paramref name="address"/>; null when the table calls it public.
    /// The last three ranges overlap the ones before them, which is why the first one counts.
    /// </summary>
    public static Range? RangeOf(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        UInt128 value = ToNumber(bytes);
        return Ranges.FirstOrDefault(range => range.Width == bytes.Length * 8 && value >= range.First && value <= range.Last);
    }

    /// <summary>An address as the number its bytes spell, most significant first.</summary>
    public static UInt128 ToNumber(byte[] bytes)
    {
        UInt128 value = UInt128.Zero;
        foreach (byte one in bytes)
        {
            value = (value << 8) | one;
        }

        return value;
    }

    /// <summary>The address of <paramref name="width"/> bits that spells <paramref name="value"/>.</summary>
    public static IPAddress ToAddress(UInt128 value, int width)
    {
        byte[] bytes = new byte[width / 8];
        for (int index = bytes.Length - 1; index >= 0; index--)
        {
            bytes[index] = (byte)(value & 0xFF);
            value >>= 8;
        }

        return new IPAddress(bytes);
    }

    private static Range Of(string notation, string first, string last)
    {
        byte[] low = IPAddress.Parse(first).GetAddressBytes();
        return new Range(notation, ToNumber(low), ToNumber(IPAddress.Parse(last).GetAddressBytes()), low.Length * 8);
    }

    /// <summary>One refused range.</summary>
    /// <param name="Notation">The range as the plan writes it.</param>
    /// <param name="First">Its first address, as a number.</param>
    /// <param name="Last">Its last address, as a number.</param>
    /// <param name="Width">32 for IPv4, 128 for IPv6.</param>
    internal sealed record Range(string Notation, UInt128 First, UInt128 Last, int Width);
}
