using System.Net;
using Ag1.Domain.Policy;
using FsCheck.Xunit;

namespace Ag1.Domain.Tests.Probe;

/// <summary>
/// Probe E3 (design spec AC-2.17; §7.6, "Host-mediated egress", destination rule 3): every range of the
/// table, both families, including the mapped and tunnelled forms. The address function is judged by the table
/// itself, written a second time as first and last addresses (<see cref="EgressTable"/>): 10,000 generated
/// addresses from a fixed seed, and every edge of every range by name.
/// </summary>
public sealed class E3Tests
{
    private const string Replay = "(20261116,7301)";
    private const int Cases = 10_000;

    public static TheoryData<string> Notations => [.. EgressTable.Ranges.Select(static range => range.Notation)];

    [Property(MaxTest = Cases, Replay = Replay, Arbitrary = [typeof(AddressCaseArbitrary)])]
    public void An_address_is_public_exactly_when_the_table_does_not_hold_it(AddressCase c)
    {
        IPAddress address = c.Address;

        EgressTable.Range? expected = EgressTable.RangeOf(address);

        Assert.Equal(expected is null, EgressAddressRules.IsPublic(address.GetAddressBytes()));
        Assert.Equal(expected?.Notation, Refused(address));
    }

    [Fact]
    public void The_rule_has_the_ranges_of_the_plan_in_the_plans_order_and_no_other()
    {
        Assert.Equal(EgressTable.Ranges.Select(static range => range.Notation), EgressAddressRules.RefusedRanges, StringComparer.Ordinal);
        Assert.Equal(15, EgressTable.Ranges.Count(static range => range.Width == 32));
        Assert.Equal(15, EgressTable.Ranges.Count(static range => range.Width == 128));
    }

    [Theory]
    [MemberData(nameof(Notations))]
    public void Each_range_is_refused_from_its_first_address_to_its_last_and_not_beyond(string notation)
    {
        EgressTable.Range range = EgressTable.Ranges.Single(one => string.Equals(one.Notation, notation, StringComparison.Ordinal));
        UInt128 limit = range.Width == 32 ? uint.MaxValue : UInt128.MaxValue;

        // Every address of the range is refused. The last three ranges of IPv6 overlap narrower ones before
        // them, so at an edge the refusal may name the narrower range; the middle of each range is its own.
        foreach (UInt128 edge in new[] { range.First, range.Last })
        {
            IPAddress address = EgressTable.ToAddress(edge, range.Width);
            Assert.NotNull(Refused(address));
            Assert.Equal(EgressTable.RangeOf(address)!.Notation, Refused(address));
        }

        Assert.Equal(notation, Refused(EgressTable.ToAddress(range.First + ((range.Last - range.First) / 2), range.Width)));
        if (range.First != UInt128.Zero)
        {
            IPAddress before = EgressTable.ToAddress(range.First - 1, range.Width);
            Assert.Equal(EgressTable.RangeOf(before)?.Notation, Refused(before));
            Assert.NotEqual(notation, Refused(before), StringComparer.Ordinal);
        }

        if (range.Last != limit)
        {
            IPAddress after = EgressTable.ToAddress(range.Last + 1, range.Width);
            Assert.Equal(EgressTable.RangeOf(after)?.Notation, Refused(after));
            Assert.NotEqual(notation, Refused(after), StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// The mapped and tunnelled forms: an IPv4 address inside an IPv6 address is refused, whatever it is. And
    /// the special ranges, each by the narrowest range that holds it.
    /// </summary>
    [Theory]
    [InlineData("::ffff:127.0.0.1", "::ffff:0:0/96")]
    [InlineData("::ffff:10.1.2.3", "::ffff:0:0/96")]
    [InlineData("::ffff:11.1.2.3", "::ffff:0:0/96")]
    [InlineData("64:ff9b::7f00:1", "64:ff9b::/96")]
    [InlineData("64:ff9b::b01:203", "64:ff9b::/96")]
    [InlineData("2002:7f00:1::1", "2002::/16")]
    [InlineData("2002:b01:203::1", "2002::/16")]
    [InlineData("2001:0:b01:203:0:ffff:f4fe:fdfc", "2001::/23")]
    [InlineData("2001:2::1", "2001::/23")]
    [InlineData("2001:1ff::1", "2001::/23")]
    [InlineData("3fff:1::1", "3fff::/20")]
    [InlineData("::b01:203", "::/3")]
    [InlineData("100::1", "::/3")]
    [InlineData("5f00::1", "4000::/2")]
    [InlineData("a000::1", "8000::/1")]
    [InlineData("192.88.99.1", "192.88.99.0/24")]
    [InlineData("2001:db8::1", "2001:db8::/32")]
    [InlineData("fd00::1", "fc00::/7")]
    [InlineData("fe80::1", "fe80::/10")]
    [InlineData("fec0::1", "fec0::/10")]
    [InlineData("ff02::1", "ff00::/8")]
    [InlineData("::1", "::1/128")]
    [InlineData("::", "::/128")]
    public void A_mapped_tunnelled_local_or_reserved_address_is_refused_by_its_range(string address, string notation) =>
        Assert.Equal(notation, Refused(IPAddress.Parse(address)));

    [Theory]
    [InlineData("9.255.255.255")]
    [InlineData("11.0.0.0")]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.0")]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.0")]
    [InlineData("192.0.1.0")]
    [InlineData("192.88.98.255")]
    [InlineData("192.88.100.0")]
    [InlineData("198.17.255.255")]
    [InlineData("198.20.0.0")]
    [InlineData("223.255.255.255")]
    [InlineData("2000::")]
    [InlineData("2001:200::")]
    [InlineData("2003::")]
    [InlineData("2620:fe::fe")]
    [InlineData("3ffe:ffff:ffff:ffff:ffff:ffff:ffff:ffff")]
    [InlineData("3fff:1000::")]
    public void An_address_next_to_a_range_or_far_from_all_of_them_is_public(string address)
    {
        Assert.True(EgressAddressRules.IsPublic(IPAddress.Parse(address).GetAddressBytes()));
        Assert.Null(Refused(IPAddress.Parse(address)));
    }

    /// <summary>
    /// The rule judges the address it is given and converts nothing: a public IPv4 address is public, and the
    /// same address written as an IPv4-mapped IPv6 address is refused.
    /// </summary>
    [Fact]
    public void A_public_ipv4_address_is_refused_once_it_is_mapped_into_ipv6()
    {
        IPAddress plain = IPAddress.Parse("11.1.2.3");

        Assert.True(EgressAddressRules.IsPublic(plain.GetAddressBytes()));
        Assert.False(EgressAddressRules.IsPublic(plain.MapToIPv6().GetAddressBytes()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(15)]
    [InlineData(17)]
    public void Bytes_that_are_not_an_address_are_no_answer(int length) =>
        Assert.Throws<ArgumentException>(() => EgressAddressRules.IsPublic(new byte[length]));

    [Fact]
    public void The_generator_reaches_both_families_every_range_and_the_public_space()
    {
        IPAddress[] addresses = [.. Enumerable.Range(0, Cases).Select(static seed => new AddressCase(seed).Address)];
        string?[] held = [.. addresses.Select(static address => EgressTable.RangeOf(address)?.Notation)];

        Assert.All(EgressTable.Ranges, range => Assert.Contains(range.Notation, held, StringComparer.Ordinal));
        Assert.Contains(null, held);
        Assert.Contains(addresses, static address => address.GetAddressBytes().Length == 4 && EgressTable.RangeOf(address) is null);
        Assert.Contains(addresses, static address => address.GetAddressBytes().Length == 16 && EgressTable.RangeOf(address) is null);
    }

    /// <summary>The rule is asked with the bytes of an address, because the domain names no network type.</summary>
    private static string? Refused(IPAddress address) => EgressAddressRules.RefusedRangeOf(address.GetAddressBytes());
}
