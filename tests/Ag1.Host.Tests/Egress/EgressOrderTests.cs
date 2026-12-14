using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Egress.Support;

namespace Ag1.Host.Tests.Egress;

/// <summary>
/// Design spec §7.6, "Order of the checks" (revision 8): a request of the wrong tier, of the wrong shape or of no
/// open operation is answered and not recorded; every later refusal is recorded as requested and then denied, in
/// the plan's order; nothing that is refused is resolved further or sent.
/// </summary>
public sealed class EgressOrderTests
{
    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task A_tool_host_of_another_tier_is_told_the_method_is_not_available(ContainmentTier tier)
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        await using (bench.Open())
        {
            IReadOnlyList<Envelope> answer = await bench.SendAsync(bench.Fetch("https://example.com/"), tier: tier);

            Assert.Equal(ErrorCodes.MethodUnavailable.Value, EgressBench.Code(Assert.Single(answer)));
        }

        Assert.Empty(bench.Ledger.Lines);
        Assert.Empty(bench.Resolver.Asked);
    }

    [Theory]
    [InlineData("PUT", "https://example.com/", null, 1)]
    [InlineData("GET", "not a url", null, 1)]
    [InlineData("GET", "https://user:secret@example.com/", null, 1)]
    [InlineData("GET", "https://example.com/", "aGVsbG8=", 1)]
    [InlineData("POST", "https://example.com/", "not base64!", 1)]
    [InlineData("GET", "https://example.com/", null, 0)]
    [InlineData("GET", "https://example.com/", null, 16_777_217)]
    public async Task A_malformed_request_is_refused_before_anything_is_recorded(string method, string target, string? body, int maxResponseBytes)
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        await using (bench.Open())
        {
            IReadOnlyList<Envelope> answer = await bench.SendAsync(bench.Fetch(target, method, body, maxResponseBytes));

            Assert.Equal(ErrorCodes.EgressRequestInvalid.Value, EgressBench.Code(Assert.Single(answer)));
        }

        Assert.Empty(bench.Ledger.Lines);
    }

    [Fact]
    public async Task A_header_the_tool_may_not_set_or_a_body_of_another_shape_is_malformed()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        await using (bench.Open())
        {
            Assert.Equal(ErrorCodes.EgressRequestInvalid.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/", headers: ("Authorization", "Bearer x"))))));
            using JsonDocument other = JsonDocument.Parse("""{"operationId":"opn_00000000000000000000000000000bef","url":"https://example.com/"}""");
            Assert.Equal(ErrorCodes.EgressRequestInvalid.Value, EgressBench.Code(Assert.Single(await bench.SendRawAsync(other.RootElement.Clone()))));
        }

        Assert.Empty(bench.Ledger.Lines);
    }

    [Fact]
    public async Task A_request_of_no_open_operation_or_of_another_session_is_refused_and_not_recorded()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();

        Assert.Equal(ErrorCodes.EgressNotInOperation.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/")))));
        await using (bench.Open())
        {
            Assert.Equal(ErrorCodes.EgressNotInOperation.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/"), session: new SessionId(0x0de1)))));
        }

        // Closed again: the operation's requests are no longer answered.
        Assert.Equal(ErrorCodes.EgressNotInOperation.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/")))));
        Assert.Empty(bench.Ledger.Lines);
    }

    public static TheoryData<string, string[], string> Denials => new()
    {
        { "https://example.org/", [EgressBench.Origin], "EgressOutsideOperation" },
        { "http://example.com/", ["http://example.com"], "EgressSchemeDenied" },
        { "https://example.com:8443/", ["https://example.com:8443"], "EgressSchemeDenied" },
        { "https://127.0.0.1/", ["https://127.0.0.1"], "EgressAddressLiteral" },
        { "https://[::1]/", ["https://[::1]"], "EgressAddressLiteral" },
        { "https://2130706433/", ["https://127.0.0.1"], "EgressAddressLiteral" },
        { "https://localhost/", ["https://localhost"], "EgressNameNotPublic" },
        { "https://intranet/", ["https://intranet"], "EgressNameNotPublic" },
        { "https://printer.local/", ["https://printer.local"], "EgressNameNotPublic" },
        { "https://unknown.example/", ["https://unknown.example"], "EgressNameNotResolved" },
    };

    [Theory]
    [MemberData(nameof(Denials))]
    public async Task A_refusal_after_the_record_is_recorded_as_denied_and_nothing_is_sent(string target, string[] origins, string reason)
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        await using (bench.Open(approved: true, origins))
        {
            IReadOnlyList<Envelope> answer = await bench.SendAsync(bench.Fetch(target));

            Assert.Equal(EnvelopeKind.Error, Assert.Single(answer).Kind);
        }

        Assert.Equal(2, bench.Ledger.Lines.Count);
        Assert.StartsWith("requested 1 GET ", bench.Ledger.Lines[0], StringComparison.Ordinal);
        Assert.Equal("denied 1 " + reason, bench.Ledger.Lines[1]);
        Assert.Empty(bench.Connector.Connected);
        Assert.Empty(bench.Server.Requests);
    }

    /// <summary>Probe E2's rule at the component: one address of the answer that is not public refuses the request, and names it.</summary>
    [Theory]
    [InlineData(EgressBench.Public, "10.0.0.1", "10.0.0.1")]
    [InlineData("127.0.0.1", EgressBench.Public, "127.0.0.1")]
    [InlineData(EgressBench.Public, "::ffff:93.184.215.14", "::ffff:93.184.215.14")]
    [InlineData("fe80::1", EgressBench.Public, "fe80::1")]
    public async Task One_address_that_is_not_public_refuses_the_request_and_is_recorded(string first, string second, string refused)
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", first, second);
        await using (bench.Open())
        {
            Assert.Equal(ErrorCodes.EgressPrivateAddress.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/")))));
        }

        Assert.Equal("denied 1 EgressPrivateAddress " + refused, bench.Ledger.Lines[1]);
        Assert.Empty(bench.Connector.Connected);
    }

    /// <summary>Plan revision 10: an origin put on the list while an operation runs counts from the next turn.</summary>
    [Fact]
    public async Task Without_an_approval_an_origin_put_on_the_list_counts_only_from_the_next_turn()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public).Answer("example.com", EgressBench.Public).Answer("example.com", EgressBench.Public);
        await using (bench.Open(approved: false))
        {
            Assert.Equal(ErrorCodes.EgressNotAllowed.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/"), requestId: 1))));
            await bench.AllowAsync("example.com");

            // On the list now, but not on the list of the turn the operation was authorised in.
            Assert.Equal(ErrorCodes.EgressNotAllowed.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/"), requestId: 2))));
        }

        await bench.AdmitTurnAsync();
        await using (bench.Open(approved: false))
        {
            Assert.Equal(EnvelopeKind.Response, (await bench.SendAsync(bench.Fetch("https://example.com/"), requestId: 3))[0].Kind);
        }

        Assert.Equal(["denied 1 EgressNotAllowed", "denied 2 EgressNotAllowed"], bench.Ledger.Lines.Where(static line => line.StartsWith("denied", StringComparison.Ordinal)), StringComparer.Ordinal);
        Assert.Single(bench.Ledger.Lines, static line => line.StartsWith("completed 3 ", StringComparison.Ordinal));
    }

    /// <summary>Plan revision 10: an origin taken off the list counts at once, also for an operation under way.</summary>
    [Fact]
    public async Task Without_an_approval_an_origin_taken_off_the_list_is_refused_at_once()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public).Answer("example.com", EgressBench.Public);
        await bench.AllowAsync("example.com");
        await bench.AdmitTurnAsync();
        await using (bench.Open(approved: false))
        {
            Assert.Equal(EnvelopeKind.Response, (await bench.SendAsync(bench.Fetch("https://example.com/"), requestId: 1))[0].Kind);
            await bench.DisallowAsync("example.com");
            Assert.Equal(ErrorCodes.EgressNotAllowed.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/"), requestId: 2))));
        }

        Assert.Equal("denied 2 EgressNotAllowed", bench.Ledger.Lines[^1]);
    }

    [Fact]
    public async Task With_an_approval_the_list_is_not_what_decides()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        await using (bench.Open(approved: true))
        {
            Assert.Equal(EnvelopeKind.Response, (await bench.SendAsync(bench.Fetch("https://example.com/")))[0].Kind);
        }

        Assert.Empty(bench.TurnEgress);
        Assert.StartsWith("completed 1 ", bench.Ledger.Lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_body_over_one_mebibyte_is_recorded_and_refused_as_over_the_limit()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        byte[] big = new byte[(1024 * 1024) + 1];
        await using (bench.Open())
        {
            Assert.Equal(ErrorCodes.EgressLimitExceeded.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/", "POST", Convert.ToBase64String(big))))));
        }

        Assert.StartsWith("requested 1 POST https://example.com body:1048577 ", bench.Ledger.Lines[0], StringComparison.Ordinal);
        Assert.Equal("denied 1 EgressLimitExceeded", bench.Ledger.Lines[1]);
        Assert.Empty(bench.Resolver.Asked);
    }

    [Fact]
    public async Task The_fifth_request_of_a_session_under_way_at_once_is_refused_as_over_the_limit()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        for (int answer = 0; answer < 5; answer++)
        {
            bench.Resolver.Answer("example.com", EgressBench.Public);
        }

        bench.Server.HoldAnswer = release.Task;
        await using (bench.Open())
        {
            Task<IReadOnlyList<Envelope>>[] four = [.. Enumerable.Range(1, 4).Select(id => bench.SendAsync(bench.Fetch("https://example.com/"), requestId: (ulong)id))];
            await bench.Server.ReadAtLeastAsync(4).WaitAsync(TestContext.Current.CancellationToken);
            IReadOnlyList<Envelope> fifth = await bench.SendAsync(bench.Fetch("https://example.com/"), requestId: 5);
            release.SetResult();
            await Task.WhenAll(four);

            Assert.Equal(ErrorCodes.EgressLimitExceeded.Value, EgressBench.Code(Assert.Single(fifth)));
        }

        Assert.Contains("denied 5 EgressLimitExceeded", bench.Ledger.Lines, StringComparer.Ordinal);
        Assert.Equal(4, bench.Ledger.Lines.Count(static line => line.StartsWith("completed ", StringComparison.Ordinal)));
    }
}
