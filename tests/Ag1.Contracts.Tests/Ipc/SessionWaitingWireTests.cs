using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Json;
using Ag1.Domain.Ids;

namespace Ag1.Contracts.Tests.Ipc;

/// <summary>
/// <c>session.list</c>'s <c>waiting</c> (2026-12-11), additive and asked for: a request as every client sent it before reads as not asking,
/// and a session listed without it is written with exactly the members it had before, so an older client, which refuses members it does
/// not know, reads the list as it did.
/// </summary>
public sealed class SessionWaitingWireTests
{
    private static readonly SessionInfoBody Listed = new(new SessionId(0x5e55), new WorkspaceId(0x3051), "active", false, null, "idle", "Build the store", null);

    [Theory]
    [InlineData("{}", null, null)]
    [InlineData("{\"includeArchived\":true}", true, null)]
    [InlineData("{\"waiting\":true}", null, true)]
    public void A_list_request_asks_for_what_waits_only_when_it_says_so(string json, bool? archived, bool? waiting)
    {
        SessionListRequestBody read = JsonSerializer.Deserialize(json, IpcJsonContext.Default.SessionListRequestBody)!;

        Assert.Equal((archived, waiting), (read.IncludeArchived, read.Waiting));
        Assert.DoesNotContain("waiting", JsonSerializer.Serialize(new SessionListRequestBody(true), IpcJsonContext.Default.SessionListRequestBody), StringComparison.Ordinal);
    }

    [Fact]
    public void A_session_with_nothing_waiting_is_written_as_before_and_one_that_waits_says_what()
    {
        string before = JsonSerializer.Serialize(Listed, IpcJsonContext.Default.SessionInfoBody);
        string waits = JsonSerializer.Serialize(Listed with { Waiting = SessionWaiting.PlanOffer, WaitingFor = "This goal is large: plan it first?" }, IpcJsonContext.Default.SessionInfoBody);

        Assert.DoesNotContain("waiting", before, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before[..^1] + ",\"waiting\":\"planOffer\",\"waitingFor\":\"This goal is large: plan it first?\"}", waits);
        Assert.Equal(Listed with { Waiting = SessionWaiting.PlanOffer, WaitingFor = "This goal is large: plan it first?" }, JsonSerializer.Deserialize(waits, IpcJsonContext.Default.SessionInfoBody));
    }

    [Fact]
    public void An_older_reader_refuses_a_member_it_does_not_know_which_is_why_the_member_is_asked_for()
    {
        // The contract's reader, like every older client's, refuses an unknown member: shown with a member no version has.
        string unknown = JsonSerializer.Serialize(Listed, IpcJsonContext.Default.SessionInfoBody)[..^1] + ",\"notAMember\":1}";

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(unknown, IpcJsonContext.Default.SessionInfoBody));
    }
}
