using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The sidebar's sessions and their housekeeping (Session-v11; the Host's session labels of 2026-12-03): pinned sessions above every
/// folder and archived ones below, busy and "waiting for you" states in a glyph and a word, rename, pin, archive, restore and delete
/// through the Host with a refusal said in its words, and a folder's preparation shown in place. Sessions are test data.
/// </summary>
public sealed class SessionCareTests
{
    private const string Id = "ses_0000000000000000000000000000000a";
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 22, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Pinned_sessions_come_first_archived_ones_last_and_folders_keep_their_order_between()
    {
        var groups = new SessionGroups();
        groups.Reconcile(
        [
            Item("ses_0000000000000000000000000000000b", "wsp_a", "notes", labels: SessionLabels.None with { Archived = true }),
            Item("ses_0000000000000000000000000000000c", "wsp_b", "ag1"),
            Item("ses_0000000000000000000000000000000d", "wsp_a", "notes"),
            Item("ses_0000000000000000000000000000000e", "wsp_b", "ag1", labels: SessionLabels.None with { Pinned = true }),
        ], Now);

        Assert.Equal(["Pinned", "notes", "ag1", "Archived"], groups.Groups.Select(static group => group.Name), StringComparer.Ordinal);
        Assert.Equal(("Pinned, 1 session", "Workspace notes, 1 session"), (groups.Groups[0].AccessibleName, groups.Groups[1].AccessibleName));
        Assert.True(groups.Groups[^1][0].IsArchived);
        Assert.True(groups.Groups[0][0].IsPinned);
    }

    [Fact]
    public void A_busy_session_shows_the_ring_and_one_that_asks_shows_the_square_and_Approval()
    {
        var busy = new SessionRow(Item(Id, "wsp_a", "notes", labels: SessionLabels.None with { Busy = true }), Now);
        var asking = new SessionRow(Item(Id, "wsp_a", "notes", labels: SessionLabels.None with { Asking = true }), Now);

        Assert.Equal(("running", true, false), (busy.Glyph, busy.IsRunning, busy.IsWaiting));
        Assert.Contains("working", busy.AccessibleName, StringComparison.Ordinal);
        Assert.Equal(("waiting", "Approval", true), (asking.Glyph, asking.Trailing, asking.TrailingIsStrong));
        Assert.Contains("waiting for you", asking.AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public void A_goal_shows_at_the_rows_end_in_one_quiet_word_and_a_stalled_one_waits_for_the_owner()
    {
        var working = new SessionRow(Item(Id, "wsp_a", "notes", labels: SessionLabels.None with { Goal = "executing" }), Now);
        var done = new SessionRow(Item(Id, "wsp_a", "notes", labels: SessionLabels.None with { Goal = "completed" }), Now);
        var stalled = new SessionRow(Item(Id, "wsp_a", "notes", labels: SessionLabels.None with { Goal = "stalled" }) with { Run = "stalled" }, Now);
        var cancelled = new SessionRow(Item(Id, "wsp_a", "notes", labels: SessionLabels.None with { Goal = "abandoned" }), Now);

        Assert.Equal(("Goal", false), (working.Trailing, working.TrailingIsStrong));
        Assert.Equal("Done", done.Trailing);
        Assert.Equal(("Stalled", true), (stalled.Trailing, stalled.IsWaiting));
        Assert.Equal(SessionRow.AgeOf(TimeSpan.FromMinutes(5), Now.AddMinutes(-5)), cancelled.Trailing);
    }

    [Fact]
    public void A_sessions_labels_or_agents_settings_changing_asks_for_the_list_again()
    {
        static Envelope Event(string method, object body) => new(EnvelopeKind.Event, 0, method, body switch
        {
            SessionChangedBody changed => IpcBody.Encode(changed),
            _ => IpcBody.Encode((SessionSettingsBody)body),
        });

        Assert.True(HostReads.AsksForTheList(Event(SessionMethods.Changed, new SessionChangedBody(SessionId.Parse(Id)))));
        Assert.True(HostReads.AsksForTheList(Event(AgentMethods.Changed, new SessionSettingsBody(4, 4, SessionId.Parse(Id), Running: 2))));
    }

    [Fact]
    public void The_agents_counter_says_how_many_of_the_limit_work_and_nothing_when_none_does()
    {
        Assert.Equal("3 of 4 agents working", (SessionLabels.None with { Agents = 4, AgentsRunning = 3 }).AgentsLine);
        Assert.Equal(string.Empty, (SessionLabels.None with { Agents = 4 }).AgentsLine);
    }

    [Fact]
    public async Task Rename_pin_archive_and_restore_are_each_one_request_and_the_list_is_read_again()
    {
        int refreshed = 0;
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script
            .Answer(SessionMethods.Rename, new EmptyBody())
            .Answer(SessionMethods.Pin, new EmptyBody())
            .Answer(SessionMethods.Archive, new EmptyBody()));
        var care = new SessionCare(() => host.Connection, new InlineUi(), () => refreshed++);

        Assert.True(await care.RenameAsync(Id, "  Tidy the notes, again\n  " + new string('x', 100)));
        Assert.True(await care.PinAsync(Id, pinned: true));
        Assert.True(await care.ArchiveAsync(Id, archived: true));
        Assert.True(await care.ArchiveAsync(Id, archived: false));

        SessionRenameBody renamed = Assert.Single(host.Bodies<SessionRenameBody>(SessionMethods.Rename));
        Assert.Equal((SessionCare.MaxTitle, true), (renamed.Title.Length, renamed.Title.StartsWith("Tidy the notes, again ", StringComparison.Ordinal) && renamed.Title.EndsWith("xxx", StringComparison.Ordinal)));
        Assert.Equal(SessionId.Parse(Id), Assert.Single(host.Bodies<SessionPinBody>(SessionMethods.Pin)).SessionId);
        Assert.Equal([true, false], host.Bodies<SessionArchiveBody>(SessionMethods.Archive).Select(static body => body.Archived));
        Assert.Equal((4, null), (refreshed, care.Notice));
    }

    [Fact]
    public async Task A_delete_says_what_the_Host_removed_and_a_refusal_is_said_in_its_words()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script
            .Answer(SessionMethods.Delete, new SessionDeleteResultBody(SessionId.Parse(Id), Closed: true, "Deleted. Its record stays until the retention setting removes it.")));
        var care = new SessionCare(() => host.Connection, new InlineUi(), static () => { });

        Assert.True(await care.DeleteAsync(Id));
        Assert.Equal("Deleted. Its record stays until the retention setting removes it.", care.Notice);

        Assert.False(await care.PinAsync(Id, pinned: true));
        Assert.StartsWith("The session was not pinned. ", care.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ultra_is_switched_for_the_session_through_its_settings()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script
            .Answer(AgentMethods.Set, new SessionSettingsBody(4, 4, SessionId.Parse(Id), Ultra: true, UltraOffered: true)));
        var care = new SessionCare(() => host.Connection, new InlineUi(), static () => { });

        Assert.True(await care.SetUltraAsync(Id, on: true));

        SessionSettingsSetBody set = Assert.Single(host.Bodies<SessionSettingsSetBody>(AgentMethods.Set));
        Assert.Equal((SessionId.Parse(Id), true, (int?)null), (set.SessionId!.Value, set.Ultra!.Value, set.Agents));
    }

    [Theory]
    [InlineData("surveying", 0, 0, "Preparing the folder: counting its files", 0)]
    [InlineData("propagating", 1_240, 3_000, "Preparing the folder: 1,240 of 3,000 files and folders", 0.4133)]
    [InlineData("verifying", 3_000, 3_000, "Preparing the folder: checking it", 1)]
    [InlineData("done", 3_000, 3_000, "", 0)]
    public void A_folders_preparation_is_said_in_place_until_it_is_done(string stage, long done, long total, string words, double fill)
    {
        System.Globalization.CultureInfo culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            (string said, double shown) = SessionCare.GrantWords(new WorkspaceGrantProgressBody(WorkspaceId.Parse("wsp_0000000000000000000000000000000a"), stage, done, total));
            Assert.Equal(words, said);
            Assert.Equal(fill, shown, 3);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    private static SessionItem Item(string id, string workspace, string name, SessionLabels? labels = null) =>
        new(id, workspace, "active", false, null, "idle", name, "A session", Now.AddMinutes(-5), Labels: labels);
}
