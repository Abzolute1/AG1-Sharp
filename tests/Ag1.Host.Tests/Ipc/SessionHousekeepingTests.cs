using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The owner's housekeeping of sessions (desktop of 2026-12-03): a session is renamed, pinned and archived, and the list shows each
/// and survives a restart; an archived one is listed only when asked for; a delete is the owner's alone, closes the session, takes
/// it off every list for good and says what stays; and every subscriber is told of each change.
/// </summary>
public sealed class SessionHousekeepingTests
{
    [Fact]
    public async Task A_session_is_renamed_pinned_and_archived_and_the_list_keeps_it_across_a_restart()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody first = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Hello.")));
        SessionInfoBody second = await owner.CreateSessionAsync(workspace.WorkspaceId, null);
        await owner.PromptAsync(first.SessionId, "Say hello.\nThen stop.");
        await owner.SubscribeAsync();

        await owner.CallAsync<SessionRenameBody, EmptyBody>(SessionMethods.Rename, new SessionRenameBody(first.SessionId, "  Greeting\nthe user  "));
        await owner.CallAsync<SessionPinBody, EmptyBody>(SessionMethods.Pin, new SessionPinBody(first.SessionId, true));
        await owner.CallAsync<SessionArchiveBody, EmptyBody>(SessionMethods.Archive, new SessionArchiveBody(second.SessionId, true));
        await owner.WaitForAsync<SessionChangedBody>(SessionMethods.Changed, one => one.SessionId == second.SessionId);
        await bench.RestartAsync();
        TestClient after = await bench.ConnectAsync();
        IReadOnlyList<SessionInfoBody> listed = await ListAsync(after);
        IReadOnlyList<SessionInfoBody> all = await ListAsync(after, includeArchived: true);

        SessionInfoBody renamed = Assert.Single(listed);
        Assert.Equal(first.SessionId, renamed.SessionId);
        Assert.Equal("Greeting the user", renamed.Title);
        Assert.True(renamed.Renamed);
        Assert.True(renamed.Pinned);
        Assert.Null(renamed.Archived);
        Assert.True(all.Single(one => one.SessionId == second.SessionId).Archived);
        Assert.Equal(3, owner.EventsOf<SessionChangedBody>(SessionMethods.Changed).Count);

        // Back to the title the first prompt gives, and out of the archive.
        await after.CallAsync<SessionRenameBody, EmptyBody>(SessionMethods.Rename, new SessionRenameBody(first.SessionId, string.Empty));
        await after.CallAsync<SessionArchiveBody, EmptyBody>(SessionMethods.Archive, new SessionArchiveBody(second.SessionId, false));
        IReadOnlyList<SessionInfoBody> restored = await ListAsync(after);
        Assert.Equal("Say hello.", restored.Single(one => one.SessionId == first.SessionId).Title);
        Assert.Null(restored.Single(one => one.SessionId == first.SessionId).Renamed);
        Assert.Contains(restored, one => one.SessionId == second.SessionId);
    }

    [Fact]
    public async Task A_delete_is_the_owners_alone_closes_the_session_and_takes_it_off_every_list_for_good()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Hello.")));
        await using TestClient script = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.AutomationRole);

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => script.CallAsync<SessionRefBody, SessionDeleteResultBody>(SessionMethods.Delete, new SessionRefBody(session.SessionId)));
        SessionDeleteResultBody deleted = await owner.CallAsync<SessionRefBody, SessionDeleteResultBody>(SessionMethods.Delete, new SessionRefBody(session.SessionId));
        HostCallException resumed = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionRefBody, SessionInfoBody>(UiMethods.SessionResume, new SessionRefBody(session.SessionId)));
        HostCallException prompted = await Assert.ThrowsAsync<HostCallException>(() => owner.PromptAsync(session.SessionId, "Hello?"));
        HostCallException twice = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionRefBody, SessionDeleteResultBody>(SessionMethods.Delete, new SessionRefBody(session.SessionId)));

        Assert.Equal("AG1-IPC-004", refused.Code);
        Assert.True(deleted.Closed);
        Assert.Contains("journal", deleted.Note, StringComparison.Ordinal);
        Assert.Contains("was deleted", resumed.Message, StringComparison.Ordinal);
        Assert.Contains("was deleted", prompted.Message, StringComparison.Ordinal);
        Assert.Contains("was deleted", twice.Message, StringComparison.Ordinal);
        Assert.Empty(await ListAsync(owner, includeArchived: true));
        Assert.Single((await bench.EventsAsync()).OfType<SessionClosed>());
    }

    [Fact]
    public async Task Retention_keeps_everything_by_default_and_its_dry_run_never_names_a_pinned_or_open_session()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
        await using HostBench bench = await HostBench.StartAsync(time: time);
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody old = await owner.CreateSessionAsync(workspace.WorkspaceId, null);
        SessionInfoBody pinned = await owner.CreateSessionAsync(workspace.WorkspaceId, null);
        SessionInfoBody open = await owner.CreateSessionAsync(workspace.WorkspaceId, null);
        SessionInfoBody deleted = await owner.CreateSessionAsync(workspace.WorkspaceId, null);
        await owner.CallAsync<SessionRefBody, EmptyBody>(UiMethods.SessionClose, new SessionRefBody(old.SessionId));
        await owner.CallAsync<SessionRefBody, EmptyBody>(UiMethods.SessionClose, new SessionRefBody(pinned.SessionId));
        await owner.CallAsync<SessionPinBody, EmptyBody>(SessionMethods.Pin, new SessionPinBody(pinned.SessionId, true));
        await owner.CallAsync<SessionRefBody, SessionDeleteResultBody>(SessionMethods.Delete, new SessionRefBody(deleted.SessionId));
        time.Advance(TimeSpan.FromDays(40));
        await using TestClient script = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.AutomationRole);

        RetentionPlanBody byDefault = await owner.CallAsync<RetentionBody, RetentionPlanBody>(RetentionMethods.Plan, new RetentionBody());
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => script.CallAsync<RetentionBody, RetentionPlanBody>(RetentionMethods.Plan, new RetentionBody(Set: true, KeepDays: 1)));
        RetentionPlanBody plan = await owner.CallAsync<RetentionBody, RetentionPlanBody>(RetentionMethods.Plan, new RetentionBody(Set: true, KeepDays: 30));
        RetentionPlanBody read = await script.CallAsync<RetentionBody, RetentionPlanBody>(RetentionMethods.Plan, new RetentionBody());
        RetentionPlanBody back = await owner.CallAsync<RetentionBody, RetentionPlanBody>(RetentionMethods.Plan, new RetentionBody(Set: true));

        Assert.Equal((null, 0), (byDefault.KeepDays, byDefault.WouldGo.Count));
        Assert.Contains("keeps everything", byDefault.Note, StringComparison.Ordinal);
        Assert.Equal("AG1-IPC-004", refused.Code);
        Assert.Equal(30, plan.KeepDays);
        Assert.Equal(((string[])[old.SessionId.ToString(), deleted.SessionId.ToString()]).Order(StringComparer.Ordinal), plan.WouldGo.Select(static one => one.SessionId.ToString()).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.True(plan.WouldGo.Single(one => one.SessionId == deleted.SessionId).Deleted);
        Assert.DoesNotContain(plan.WouldGo, one => one.SessionId == pinned.SessionId || one.SessionId == open.SessionId);
        Assert.Equal(1, plan.KeptPinned);
        Assert.Contains("dry run: nothing is removed", plan.Note, StringComparison.Ordinal);
        Assert.Equal(plan.WouldGo.Count, read.WouldGo.Count);
        Assert.Null(back.KeepDays);
        Assert.Equal(4, (await bench.EventsAsync()).OfType<SessionCreated>().Count());
    }

    private static async Task<IReadOnlyList<SessionInfoBody>> ListAsync(TestClient client, bool includeArchived = false) =>
        (await client.CallAsync<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, new SessionListRequestBody(includeArchived ? true : null))).Sessions;
}
