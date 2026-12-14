using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Testing;

namespace Ag1.Domain.Tests.Ids;

public sealed class TypedIdTests
{
    private const string Hex = "0123456789abcdef0123456789abcdef";

    public static TheoryData<IdProbe> Probes => [.. IdProbe.All];

    [Fact]
    public void There_are_sixteen_types_with_the_prefixes_of_the_plan()
    {
        string[] expected = ["ses", "wsp", "gol", "trn", "opn", "apr", "tkt", "evt", "art", "epi", "mem", "cap", "sub", "job", "vrf", "led", "ent", "tdo", "pln", "rsv", "cpt"];

        Assert.Equal(expected, IdProbe.All.Select(static p => p.Prefix), StringComparer.Ordinal);
        Assert.Equal(21, IdProbe.All.Select(static p => p.Name).Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(Probes))]
    public void Text_form_round_trips(IdProbe probe)
    {
        UInt128[] values = [UInt128.Zero, UInt128.One, UInt128.MaxValue, UInt128.Parse("12345678901234567890123456789")];

        foreach (UInt128 value in values)
        {
            string text = probe.Format(value);

            Assert.Equal(36, text.Length);
            Assert.StartsWith(probe.Prefix + "_", text, StringComparison.Ordinal);
            Assert.Equal(text, text.ToLowerInvariant());
            Assert.Equal((true, value), probe.TryParse(text));
            Assert.Equal(value, probe.Parse(text));
        }
    }

    [Theory]
    [MemberData(nameof(Probes))]
    public void Wrong_prefix_is_rejected(IdProbe probe)
    {
        string other = string.Equals(probe.Prefix, "ses", StringComparison.Ordinal) ? "wsp" : "ses";

        Assert.False(probe.TryParse($"{other}_{Hex}").Ok);
        Assert.False(probe.TryParse($"{probe.Prefix.ToUpperInvariant()}_{Hex}").Ok);
        Assert.False(probe.TryParse($"{probe.Prefix}-{Hex}").Ok);
    }

    [Theory]
    [MemberData(nameof(Probes))]
    public void Wrong_length_is_rejected(IdProbe probe)
    {
        Assert.False(probe.TryParse($"{probe.Prefix}_{Hex[..31]}").Ok);
        Assert.False(probe.TryParse($"{probe.Prefix}_{Hex}0").Ok);
        Assert.False(probe.TryParse($"{probe.Prefix}_").Ok);
        Assert.False(probe.TryParse(string.Empty).Ok);
        Assert.False(probe.TryParse(null).Ok);
    }

    [Theory]
    [MemberData(nameof(Probes))]
    public void Uppercase_and_non_hex_digits_are_rejected(IdProbe probe)
    {
        Assert.False(probe.TryParse($"{probe.Prefix}_{Hex.ToUpperInvariant()}").Ok);
        Assert.False(probe.TryParse($"{probe.Prefix}_{Hex[..31]}g").Ok);
        Assert.False(probe.TryParse($"{probe.Prefix}_{Hex[..31]} ").Ok);
    }

    [Theory]
    [MemberData(nameof(Probes))]
    public void Parse_throws_a_validation_error(IdProbe probe)
    {
        MalformedValueException error = Assert.Throws<MalformedValueException>(() => probe.Parse("nonsense"));

        Assert.Equal(ErrorCodes.IdMalformed, error.Code);
        Assert.Equal(ErrorClass.Validation, error.Class);
    }

    [Fact]
    public void Typed_wrappers_delegate_to_the_shared_codec()
    {
        var source = new SequentialIdSource();
        SessionId session = SessionId.New(source);
        OperationId operation = OperationId.New(source);

        Assert.Equal("ses_00000000000000000000000000000001", session.ToString());
        Assert.Equal("opn_00000000000000000000000000000002", operation.ToString());
        Assert.Equal(session, SessionId.Parse(session.ToString()));
        Assert.True(OperationId.TryParse(operation.ToString(), out OperationId parsed));
        Assert.Equal(operation, parsed);
        Assert.False(SessionId.TryParse(operation.ToString(), out _));
    }

    [Fact]
    public void Production_ids_increase_strictly_in_ordinal_order_when_the_clock_advances()
    {
        var clock = TestClock.Create();
        var source = new UuidV7IdSource(clock);
        string previous = TypedId.Format(EventId.New(source));

        for (int i = 0; i < 10_000; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(1));
            string current = TypedId.Format(EventId.New(source));

            Assert.True(string.CompareOrdinal(previous, current) < 0, $"draw {i}: {previous} !< {current}");
            previous = current;
        }
    }

    [Fact]
    public void Production_ids_are_version_7_and_carry_the_clock()
    {
        var clock = TestClock.Create();
        string hex = TypedId.Format(EventId.New(new UuidV7IdSource(clock)))[4..];

        Assert.Equal('7', hex[12]);
        Assert.Equal(clock.GetUtcNow().ToUnixTimeMilliseconds(), Convert.ToInt64(hex[..12], 16));
    }

    [Fact]
    public void Sequential_source_is_deterministic_and_thread_safe()
    {
        var source = new SequentialIdSource();
        var seen = new System.Collections.Concurrent.ConcurrentBag<UInt128>();

        Parallel.For(0, 1_000, _ => seen.Add(source.Next()));

        Assert.Equal(Enumerable.Range(1, 1_000).Select(static i => (UInt128)i), seen.Order());
    }
}
