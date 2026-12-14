using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>session.events</c> (2026-12-10): one session's journal events in stream order, page by page, for the owner alone; none of another
/// session's; refused for a session the journal does not have and for a page it cannot give.
/// </summary>
public sealed class SessionEventsTests
{
    [Fact]
    public async Task The_owner_reads_one_sessions_events_in_stream_order_page_by_page_and_nothing_of_another()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody first = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("One.")));
        SessionInfoBody second = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Two.")));
        await owner.PromptAsync(first.SessionId, "say one");
        await owner.PromptAsync(second.SessionId, "say two");

        SessionEventsBody all = await ReadAsync(owner, first.SessionId);
        SessionEventsBody page = await ReadAsync(owner, first.SessionId, 0, 2);
        SessionEventsBody next = await ReadAsync(owner, first.SessionId, page.Events[^1].StreamSeq, 2);

        string stream = StreamId.ForSession(first.SessionId).ToString();
        Assert.False(all.More);
        Assert.All(all.Events, one => Assert.Equal(stream, one.Stream));
        Assert.Equal(Enumerable.Range(1, all.Events.Count).Select(static n => (long)n), all.Events.Select(static one => one.StreamSeq));
        Assert.Equal(EventTypes.SessionCreated, all.Events[0].Type);
        Assert.Contains(all.Events, static one => string.Equals(one.Type, EventTypes.TurnModelResponded, StringComparison.Ordinal));
        Assert.Contains(all.Events, static one => string.Equals(one.Type, EventTypes.TurnEnded, StringComparison.Ordinal));
        Assert.True(page.More);
        Assert.Equal(all.Events.Take(2).Select(static one => one.Seq), page.Events.Select(static one => one.Seq));
        Assert.Equal(all.Events.Skip(2).Take(2).Select(static one => one.Seq), next.Events.Select(static one => one.Seq));
    }

    [Fact]
    public async Task Another_role_an_unknown_session_and_a_page_out_of_bounds_are_refused()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Unused.")));
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        HostCallException role = await Assert.ThrowsAsync<HostCallException>(() => ReadAsync(automation, session.SessionId));
        HostCallException unknown = await Assert.ThrowsAsync<HostCallException>(() => ReadAsync(owner, new SessionId(999)));
        HostCallException empty = await Assert.ThrowsAsync<HostCallException>(() => ReadAsync(owner, session.SessionId, 0, 0));
        HostCallException large = await Assert.ThrowsAsync<HostCallException>(() => ReadAsync(owner, session.SessionId, 0, SessionEventsBody.MostEvents + 1));
        HostCallException before = await Assert.ThrowsAsync<HostCallException>(() => ReadAsync(owner, session.SessionId, -1));

        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, role.Code);
        Assert.Equal(ErrorCodes.EntityNotFound.Value, unknown.Code);
        Assert.Equal([ErrorCodes.TextMalformed.Value, ErrorCodes.TextMalformed.Value, ErrorCodes.TextMalformed.Value], [empty.Code, large.Code, before.Code]);
    }

    private static Task<SessionEventsBody> ReadAsync(TestClient client, SessionId session, long after = 0, int max = SessionEventsBody.MostEvents) =>
        client.CallAsync<SessionEventsReadBody, SessionEventsBody>(SessionMethods.Events, new SessionEventsReadBody(session, after, max));
}
