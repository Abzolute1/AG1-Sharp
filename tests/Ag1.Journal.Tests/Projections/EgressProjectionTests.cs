using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The egress rows of design spec §7.3.4 (plan revisions 7 and 8): a request the Host was asked to make
/// belongs to a started operation and is numbered within it; exactly one of completed, denied and failed
/// closes it, once. And the policy's egress list is a set of entries, each change naming the revision it
/// leads to.
/// </summary>
public sealed class EgressProjectionTests : OpenJournalTest
{
    private const string Origin = "https://example.com";

    private static readonly Sha256Digest Url = Sha256Digest.Compute("https://example.com/a"u8);
    private static readonly Sha256Digest Body = Sha256Digest.Compute("body"u8);
    private static readonly Sha256Digest Response = Sha256Digest.Compute("response"u8);
    private static readonly PolicyDocument Default = PolicyDocument.Default;
    private static readonly EgressAllowEntry Exact = EgressAllowEntry.Create("example.com");
    private static readonly EgressAllowEntry Under = EgressAllowEntry.Create("*.example.org");

    [Fact]
    public async Task A_request_of_a_started_operation_is_recorded_open()
    {
        OperationId operation = await Session.StartNewOperationAsync();

        AppendReceipt receipt = await Session.AppendAsync(new EgressRequested(operation, 1, "POST", Origin, Url, 4, Body));

        Assert.Equal(
            new EgressRow(operation, 1, EgressState.Requested, "POST", Origin, Url, Body, 4, null, null, null, null, null, null, receipt.FirstSeq, null),
            await EgressAsync(operation, 1));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Each_of_the_three_closing_events_closes_exactly_one_request_with_what_it_carries()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.AppendAsync(Get(operation, 1), Get(operation, 2), Get(operation, 3));

        AppendReceipt completed = await Session.AppendAsync(new EgressCompleted(operation, 1, 200, "203.0.113.7", Response, 8, Truncated: true));
        AppendReceipt denied = await Session.AppendAsync(new EgressDenied(operation, 2, "EgressPrivateAddress", "10.0.0.1"));
        AppendReceipt failed = await Session.AppendAsync(new EgressFailed(operation, 3, "AG1-EGR-009"));

        EgressRow first = await EgressAsync(operation, 1);
        EgressRow second = await EgressAsync(operation, 2);
        EgressRow third = await EgressAsync(operation, 3);
        Assert.Equal((EgressState.Completed, 200, "203.0.113.7", Response, 8L, true, completed.FirstSeq), (first.State, first.Status, first.RemoteAddress, first.ResponseSha256, first.ResponseBytes, first.Truncated, first.ClosedSeq));
        Assert.Equal((EgressState.Denied, "EgressPrivateAddress", "10.0.0.1", denied.FirstSeq), (second.State, second.Reason, second.RemoteAddress, second.ClosedSeq));
        Assert.Equal((EgressState.Failed, "AG1-EGR-009", failed.FirstSeq), (third.State, third.Reason, third.ClosedSeq));
        Assert.Null(third.Status);
        JournalAssert.Valid(Journal);

        await using JournalReader reader = Journal.OpenReader();
        Assert.Equal([1, 2, 3], (await reader.ListEgressAsync(Ct)).Select(static row => row.RequestSeq));
        Assert.Equal(3, (await reader.GetStatisticsAsync(Ct)).EgressRequests);
    }

    [Fact]
    public async Task A_denial_without_an_address_and_a_request_without_a_body_leave_those_absent()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.AppendAsync(Get(operation, 1));
        await Session.AppendAsync(new EgressDenied(operation, 1, "EgressSchemeDenied"));

        EgressRow row = await EgressAsync(operation, 1);
        Assert.Equal((EgressState.Denied, "EgressSchemeDenied"), (row.State, row.Reason));
        Assert.Null(row.RemoteAddress);
        Assert.Null(row.BodySha256);
        Assert.Equal(0, row.BodyBytes);
    }

    [Fact]
    public async Task A_request_needs_a_started_operation_of_this_session_and_the_next_number()
    {
        OperationId proposed = await Session.ProposeAsync();
        OperationId started = await Session.StartNewOperationAsync();
        OperationId settled = await Session.StartNewOperationAsync();
        await Session.SucceedAsync(settled);

        await RejectedAsync(ErrorCodes.PreconditionViolated, Get(proposed, 1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Get(settled, 1));
        await RejectedAsync(ErrorCodes.EntityNotFound, Get(new OperationId(424_242), 1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Get(started, 2));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Get(started, 0));
        await Session.AppendAsync(Get(started, 1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Get(started, 1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Get(started, 3));
        await Session.AppendAsync(Get(started, 2));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_malformed_request_is_refused()
    {
        OperationId operation = await Session.StartNewOperationAsync();

        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressRequested(operation, 1, "PUT", Origin, Url, 0));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressRequested(operation, 1, "get", Origin, Url, 0));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressRequested(operation, 1, "GET", "example.com", Url, 0));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressRequested(operation, 1, "GET", "https://example.com/path", Url, 0));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressRequested(operation, 1, "GET", "https://EXAMPLE.com", Url, 0));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressRequested(operation, 1, "POST", Origin, Url, 4));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressRequested(operation, 1, "POST", Origin, Url, 0, Body));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressRequested(operation, 1, "POST", Origin, Url, -1));

        // A request the rules will refuse is recorded with the origin it named, whatever its scheme or host.
        await Session.AppendAsync(new EgressRequested(operation, 1, "GET", "http://example.com:8080", Url, 0));
        await Session.AppendAsync(new EgressRequested(operation, 2, "GET", "https://127.0.0.1", Url, 0));
    }

    [Fact]
    public async Task A_request_is_closed_once_and_only_if_it_exists()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.AppendAsync(Get(operation, 1));

        await RejectedAsync(ErrorCodes.EntityNotFound, new EgressFailed(operation, 2, "AG1-EGR-010"));
        await RejectedAsync(ErrorCodes.EntityNotFound, new EgressFailed(new OperationId(424_242), 1, "AG1-EGR-010"));
        await Session.AppendAsync(new EgressFailed(operation, 1, "AG1-EGR-010"));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new EgressFailed(operation, 1, "AG1-EGR-010"));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new EgressDenied(operation, 1, "EgressNotAllowed"));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new EgressCompleted(operation, 1, 200, "203.0.113.7", Response, 0, Truncated: false));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_malformed_closing_event_is_refused_and_leaves_the_request_open()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.AppendAsync(Get(operation, 1));

        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressCompleted(operation, 1, 99, "203.0.113.7", Response, 0, Truncated: false));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressCompleted(operation, 1, 600, "203.0.113.7", Response, 0, Truncated: false));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressCompleted(operation, 1, 200, " ", Response, 0, Truncated: false));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressCompleted(operation, 1, 200, "203.0.113.7", Response, -1, Truncated: false));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressDenied(operation, 1, string.Empty));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressDenied(operation, 1, "not a token"));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressDenied(operation, 1, "EgressPrivateAddress", string.Empty));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new EgressFailed(operation, 1, string.Empty));

        Assert.Equal(EgressState.Requested, (await EgressAsync(operation, 1)).State);
    }

    /// <summary>A request a crash left open stays open: recovery interrupts its operation and adds nothing about the request (SI-12).</summary>
    [Fact]
    public async Task A_request_left_open_by_a_restart_stays_open()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.AppendAsync(Get(operation, 1));

        await ReopenAsync();

        Assert.Equal(EgressState.Requested, (await EgressAsync(operation, 1)).State);
        Assert.Null((await EgressAsync(operation, 1)).ClosedSeq);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Egress_entries_are_read_back_as_the_set_the_events_describe()
    {
        PolicyDocument one = Default.WithEgress(Exact);
        PolicyDocument both = one.WithEgress(Under);

        await PolicyStream.AppendAsync(Journal, Writer, Added(Default, Exact), Added(one, Under));
        PolicyDocument stored = await PolicyAsync();
        await PolicyStream.AppendAsync(Journal, Writer, Removed(both, Exact));
        PolicyDocument afterRemoval = await PolicyAsync();

        Assert.Equal(both.Revision, stored.Revision);
        Assert.Equal(["*.example.org", "example.com"], stored.Egress.Select(static entry => entry.Host), StringComparer.Ordinal);
        Assert.Equal(both.WithoutEgress(Exact).Revision, afterRemoval.Revision);
        Assert.Equal(Under, Assert.Single(afterRemoval.Egress));
        JournalAssert.Valid(Journal);
        await using JournalReader reader = Journal.OpenReader();
        Assert.Equal(1, (await reader.GetStatisticsAsync(Ct)).PolicyEgressEntries);
    }

    [Fact]
    public async Task The_egress_list_stands_beside_the_mode_and_the_rules_and_survives_a_restart()
    {
        PolicyDocument expected = Default.WithMode(SessionMode.Autonomous).WithRule(PolicyStream.Docs).WithEgress(Under);
        await PolicyStream.AppendAsync(
            Journal,
            Writer,
            PolicyStream.Mode(Default, SessionMode.Autonomous),
            Added(Default.WithMode(SessionMode.Autonomous), Under),
            PolicyStream.Add(Default.WithMode(SessionMode.Autonomous).WithEgress(Under), PolicyStream.Docs));

        await ReopenAsync();

        PolicyDocument stored = await PolicyAsync();
        Assert.Equal(expected.Revision, stored.Revision);
        Assert.Equal(expected.Egress, stored.Egress);
        Assert.Equal(expected.Rules, stored.Rules);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task An_egress_event_must_change_the_list_and_name_the_revision_after_it()
    {
        PolicyDocument one = Default.WithEgress(Exact);
        await PolicyStream.AppendAsync(Journal, Writer, Added(Default, Exact));

        await RejectedPolicyAsync(ErrorCodes.PreconditionViolated, Added(one, Exact));
        await RejectedPolicyAsync(ErrorCodes.PreconditionViolated, Removed(one, Under));
        await RejectedPolicyAsync(ErrorCodes.PayloadInvalid, new PolicyEgressAdded(PolicyEgressData.From(Under), one.Revision));
        await RejectedPolicyAsync(ErrorCodes.PayloadInvalid, new PolicyEgressRemoved(PolicyEgressData.From(Exact), one.Revision));

        Assert.Equal(one.Revision, (await PolicyAsync()).Revision);
    }

    [Theory]
    [InlineData("Example.com", 443, "https")]
    [InlineData("example.com", 80, "https")]
    [InlineData("example.com", 443, "http")]
    [InlineData("localhost", 443, "https")]
    [InlineData("intranet", 443, "https")]
    [InlineData("*.local", 443, "https")]
    [InlineData("10.0.0.1", 443, "https")]
    [InlineData("", 443, "https")]
    public async Task A_malformed_egress_entry_is_refused(string host, int port, string scheme)
    {
        PolicyRevision any = Default.Revision;

        await RejectedPolicyAsync(ErrorCodes.PayloadInvalid, new PolicyEgressAdded(new PolicyEgressData(host, port, scheme), any));

        Assert.Empty((await PolicyAsync()).Egress);
    }

    private static EgressRequested Get(OperationId operation, int requestSeq) => new(operation, requestSeq, "GET", Origin, Url, 0);

    private static PolicyEgressAdded Added(PolicyDocument before, EgressAllowEntry entry) => new(PolicyEgressData.From(entry), before.WithEgress(entry).Revision);

    private static PolicyEgressRemoved Removed(PolicyDocument before, EgressAllowEntry entry) => new(PolicyEgressData.From(entry), before.WithoutEgress(entry).Revision);

    private Task<Ag1Exception> RejectedPolicyAsync(ErrorCode code, params EventPayload[] payloads) =>
        JournalAssert.RejectedAsync(Journal, code, () => PolicyStream.AppendAsync(Journal, Writer, payloads));

    private async Task<EgressRow> EgressAsync(OperationId operation, int requestSeq)
    {
        await using JournalReader reader = Journal.OpenReader();
        return (await reader.FindEgressAsync(operation, requestSeq, Ct))!;
    }

    private async Task<PolicyDocument> PolicyAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.GetPolicyAsync(Ct);
    }
}
