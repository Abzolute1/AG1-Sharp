using Ag1.Probe.Run;
using Ag1.Probe.Tests.Support;

namespace Ag1.Probe.Tests.Run;

/// <summary>
/// N1's own query and the harness's responder (contract 9, revision 16, rows S-P2-04 and B-P4-04): the query is a
/// standard DNS query for the name, the responder answers the run's name and refuses any other, and outside every
/// tier N1's control reaches the responder and leaves the system resolver alone.
/// </summary>
public sealed class DnsQueryTests
{
    [Fact]
    public void The_probes_own_query_asks_for_the_a_record_of_the_name()
    {
        byte[] query = DnsMessage.QueryFor("abc.test");

        Assert.Equal([0x41, 0x47, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0], query[..12]);
        Assert.Equal([3, (byte)'a', (byte)'b', (byte)'c', 4, (byte)'t', (byte)'e', (byte)'s', (byte)'t', 0, 0, 1, 0, 1], query[12..]);
        Assert.Throws<ArgumentException>(static () => DnsMessage.QueryFor(new string('a', 64) + ".test"));
    }

    [Fact]
    public void The_responder_answers_its_own_name_and_refuses_any_other()
    {
        byte[] query = DnsMessage.QueryFor("abc.test");

        byte[] known = DnsResponder.Reply(query, "abc.test")!;
        byte[] unknown = DnsResponder.Reply(query, "xyz.test")!;

        Assert.Equal([0x41, 0x47, 0x85, 0x00, 0, 1, 0, 1], known[..8]);
        Assert.Equal([192, 0, 2, 1], known[^4..]);
        Assert.Equal([0x41, 0x47, 0x85, 0x03, 0, 1, 0, 0], unknown[..8]);
        Assert.Null(DnsResponder.Reply(query.AsSpan(0, 10), "abc.test"));
    }

    [Fact]
    public async Task Outside_every_tier_N1_is_answered_by_the_responder_and_leaves_the_system_resolver_alone()
    {
        await using var responder = new DnsResponder();
        ProbePlan plan = FileProbeTests.Plan(Path.GetTempPath()) with { DnsName = responder.Name, DnsServerPort = responder.Port, OutsideEveryTier = true };

        Attempt control = NetworkProbes.ResolveName(plan);

        Assert.Equal(Attempt.Allowed("system:not attempted own:0"), control);
        Assert.Equal(1, responder.Queries);
    }
}
