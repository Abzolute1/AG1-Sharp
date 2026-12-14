namespace Ag1.Domain.Policy;

/// <summary>
/// The address rule of Host-mediated egress (design spec §7.6, "Host-mediated egress", destination rule 3):
/// the Host connects for a tool in tier T3 only to an address that is public, and an address is public exactly
/// when it lies in none of the ranges the plan tabulates. The table is the whole rule: nothing else about an
/// address is looked at. For IPv6 the table leaves only global unicast (2000::/3) without its special ranges.
/// </summary>
/// <remarks>
/// The domain names no network type (§5.1, AC-1.03), so an address is given here as its bytes in network
/// order: 4 for IPv4, 16 for IPv6. Whoever holds an address object passes its bytes.
/// </remarks>
public static class EgressAddressRules
{
    private static readonly AddressRange[] Ranges =
    [
        // IPv4, in the plan's order.
        new("0.0.0.0/8", 8, 4, 0),
        new("10.0.0.0/8", 8, 4, 10),
        new("100.64.0.0/10", 10, 4, 100, 64),
        new("127.0.0.0/8", 8, 4, 127),
        new("169.254.0.0/16", 16, 4, 169, 254),
        new("172.16.0.0/12", 12, 4, 172, 16),
        new("192.0.0.0/24", 24, 4, 192, 0, 0),
        new("192.0.2.0/24", 24, 4, 192, 0, 2),
        new("192.88.99.0/24", 24, 4, 192, 88, 99),
        new("192.168.0.0/16", 16, 4, 192, 168),
        new("198.18.0.0/15", 15, 4, 198, 18),
        new("198.51.100.0/24", 24, 4, 198, 51, 100),
        new("203.0.113.0/24", 24, 4, 203, 0, 113),
        new("224.0.0.0/4", 4, 4, 224),
        new("240.0.0.0/4", 4, 4, 240),

        // IPv6, in the plan's order: unspecified, loopback, IPv4-mapped, NAT64, protocol assignments (Teredo
        // among them), documentation, 6to4, documentation again, unique local, link-local, site-local,
        // multicast; and then everything else that is not global unicast (2000::/3). A refusal names the first
        // range that holds the address, so the ranges that say why come before the last three.
        new("::/128", 128, 16),
        new("::1/128", 128, 16, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1),
        new("::ffff:0:0/96", 96, 16, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0xFF),
        new("64:ff9b::/96", 96, 16, 0x00, 0x64, 0xFF, 0x9B),
        new("2001::/23", 23, 16, 0x20, 0x01, 0x00),
        new("2001:db8::/32", 32, 16, 0x20, 0x01, 0x0D, 0xB8),
        new("2002::/16", 16, 16, 0x20, 0x02),
        new("3fff::/20", 20, 16, 0x3F, 0xFF, 0x00),
        new("fc00::/7", 7, 16, 0xFC),
        new("fe80::/10", 10, 16, 0xFE, 0x80),
        new("fec0::/10", 10, 16, 0xFE, 0xC0),
        new("ff00::/8", 8, 16, 0xFF),
        new("::/3", 3, 16),
        new("4000::/2", 2, 16, 0x40),
        new("8000::/1", 1, 16, 0x80),
    ];

    /// <summary>The refused ranges in CIDR notation: IPv4 first, each family in the plan's order.</summary>
    public static IReadOnlyList<string> RefusedRanges { get; } = [.. Ranges.Select(static range => range.Text)];

    /// <summary>Whether the Host may connect to <paramref name="address"/>: it lies in no refused range.</summary>
    /// <param name="address">The address in network order: 4 bytes for IPv4, 16 for IPv6.</param>
    /// <exception cref="ArgumentException">The address is neither 4 nor 16 bytes long.</exception>
    public static bool IsPublic(ReadOnlySpan<byte> address) => RefusedRangeOf(address) is null;

    /// <summary>The refused range <paramref name="address"/> lies in, in CIDR notation; null when it is public.</summary>
    /// <param name="address">The address in network order: 4 bytes for IPv4, 16 for IPv6.</param>
    /// <exception cref="ArgumentException">The address is neither 4 nor 16 bytes long.</exception>
    public static string? RefusedRangeOf(ReadOnlySpan<byte> address)
    {
        if (address.Length is not (4 or 16))
        {
            throw new ArgumentException("An address is 4 or 16 bytes long.", nameof(address));
        }

        foreach (AddressRange range in Ranges)
        {
            if (range.Contains(address))
            {
                return range.Text;
            }
        }

        return null;
    }

    /// <summary>One range of the table: a prefix and how many of its leading bits count.</summary>
    private sealed class AddressRange
    {
        private readonly byte[] _prefix;
        private readonly int _bits;

        /// <summary>Creates a range from its notation and, apart from it, the bytes and the bit count the notation stands for.</summary>
        /// <param name="text">The range as the plan writes it.</param>
        /// <param name="bits">How many leading bits of the prefix count.</param>
        /// <param name="length">The length of an address of this family in bytes.</param>
        /// <param name="leading">The first bytes of the prefix; the rest are zero.</param>
        public AddressRange(string text, int bits, int length, params ReadOnlySpan<byte> leading)
        {
            _prefix = new byte[length];
            leading.CopyTo(_prefix);
            _bits = bits;
            Text = text;
        }

        public string Text { get; }

        /// <summary>Whether an address of this range's family starts with the range's prefix.</summary>
        public bool Contains(ReadOnlySpan<byte> address)
        {
            if (address.Length != _prefix.Length)
            {
                return false;
            }

            int whole = _bits / 8;
            if (!address[..whole].SequenceEqual(_prefix.AsSpan(0, whole)))
            {
                return false;
            }

            int rest = _bits % 8;
            if (rest == 0)
            {
                return true;
            }

            int mask = (0xFF << (8 - rest)) & 0xFF;
            return (address[whole] & mask) == (_prefix[whole] & mask);
        }
    }
}
