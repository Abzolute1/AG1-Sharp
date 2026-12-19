using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// No pile of rows named "New session" (the owner's screenshot of 2026-12-03): a chat with no message yet is not listed, in the sidebar
/// or the palette; New session opens the empty chat again instead of making another, and a folder's New session its empty session; a
/// chat takes its title from its first message. Nothing is deleted. The chats are test data: a real chat lives in the owner's own
/// folder, which a test must not grant.
/// </summary>
public sealed class BlankChatTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Chats = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AG1 Sharp");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_chat_with_no_message_yet_is_not_listed_and_is_listed_from_its_first_message_under_that_title()
    {
        SessionItem blank = Chat("ses_1");
        SessionItem titled = Chat("ses_2") with { Heading = "Plan the trip to Oslo" };

        Assert.Equal((true, true, false), (blank.IsChat, blank.IsBlank, blank.IsListed));
        Assert.Equal((false, true), (titled.IsBlank, titled.IsListed));
        Assert.Equal("Plan the trip to Oslo", titled.Name);

        // Whatever runs, waits or was renamed by the owner is listed, title or not; a session in a folder is listed as it always was.
        Assert.True((blank with { Run = "running" }).IsListed);
        Assert.True((blank with { Labels = SessionLabels.None with { Busy = true } }).IsListed);
        Assert.True((blank with { Labels = SessionLabels.None with { Asking = true } }).IsListed);
        Assert.True((blank with { Heading = "My own title", Labels = SessionLabels.None with { Renamed = true } }).IsListed);
        Assert.True(new SessionItem("ses_3", "wsp_f", "active", false, null, "idle", "notes", WorkspacePath: @"C:\work\notes").IsListed);
    }

    [Fact]
    public void The_sidebar_leaves_out_empty_chats_and_shows_a_chats_row_once_its_first_message_titles_it()
    {
        var grouped = new SessionGroups();
        SessionItem older = Chat("ses_1") with { Heading = "Plan the trip to Oslo" };
        SessionItem[] listed = [older, Chat("ses_2"), Chat("ses_3")];

        grouped.Reconcile(listed, Now);
        Assert.Equal(["ses_1"], grouped.Rows.Select(static row => row.SessionId), StringComparer.Ordinal);
        Assert.DoesNotContain(grouped.Rows, static row => string.Equals(row.Title, "New session", StringComparison.Ordinal));

        grouped.Open("ses_3");
        grouped.Reconcile([older, listed[1], listed[2] with { Heading = "What is the tallest tree?" }], Now);

        Assert.Equal(["ses_3", "ses_1"], grouped.Rows.Select(static row => row.SessionId), StringComparer.Ordinal);
        SessionRow first = grouped.Rows.First();
        Assert.Equal(("What is the tallest tree?", true), (first.Title, first.IsOpen));
        Assert.Equal("Chats", Assert.Single(grouped.Groups).Name);
    }

    [Fact]
    public void New_session_opens_the_empty_chat_again_the_open_one_first_else_the_newest_and_never_a_closed_archived_or_titled_one()
    {
        SessionItem titled = Chat("ses_1") with { Heading = "Plan the trip to Oslo" };
        SessionItem older = Chat("ses_2");
        SessionItem newer = Chat("ses_3");
        SessionItem closed = Chat("ses_4") with { State = "closed" };
        SessionItem archived = Chat("ses_5") with { Labels = SessionLabels.None with { Archived = true } };
        SessionItem paused = Chat("ses_6") with { State = "suspended" };
        SessionItem inFolder = new("ses_7", "wsp_f", "active", false, null, "idle", "notes", WorkspacePath: @"C:\work\notes");

        Assert.Same(newer, BlankSessions.Reusable([titled, older, newer, closed, archived], workspaceId: null, openId: null));
        Assert.Same(older, BlankSessions.Reusable([titled, older, newer], workspaceId: null, openId: "ses_2"));
        Assert.Same(newer, BlankSessions.Reusable([titled, older, newer], workspaceId: null, openId: "ses_1"));
        Assert.Same(paused, BlankSessions.Reusable([titled, paused], workspaceId: null, openId: null));
        Assert.Null(BlankSessions.Reusable([titled, closed, archived, inFolder], workspaceId: null, openId: null));

        // A folder's New session opens that folder's empty session, never a chat's.
        Assert.Same(inFolder, BlankSessions.Reusable([newer, inFolder], workspaceId: "wsp_f", openId: null));
        Assert.Null(BlankSessions.Reusable([newer, inFolder with { Heading = "Tidy the notes" }], workspaceId: "wsp_f", openId: null));
    }

    [Fact]
    public void A_window_opened_with_only_an_empty_chat_makes_no_new_chat()
    {
        var setup = new HostSetupBody(ModelReady: true, ModelsAvailable: 1, ["anthropic"], [], FolderGranted: true);

        // The start makes none either: a chat is made by the first send from it (2026-12-12).
        Assert.Equal(FirstRunStep.Start, FirstRun.Of(setup, sessions: 0));
        Assert.Equal(FirstRunStep.Start, FirstRun.Of(setup, sessions: 1));
    }

    [Fact]
    public async Task Against_the_Host_New_session_makes_one_where_every_session_has_a_message_and_then_opens_that_one_again()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory("blank-notes"));
        SessionInfoBody talked = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Sorted.")));
        await owner.PromptAsync(talked.SessionId, "Sort the notes by date");
        string folder = TypedId.Format(workspace.WorkspaceId);
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        Assert.Equal("Sort the notes by date", Assert.Single(ui.Read(() => shell.Sessions.ToArray())).Name);

        string?[] started = await Task.WhenAll(shell.NewSessionAsync(folder, Ct), shell.NewSessionAsync(folder, Ct));
        Assert.Equal(started[0], started[1]);
        string made = Assert.IsType<string>(shell.SelectedSession?.SessionId);
        shell.SelectedSession = null;
        await shell.NewSessionAsync(folder, Ct);
        await shell.NewSessionAsync(folder, Ct);

        Assert.Equal(2, ui.Read(() => shell.Sessions.Count));
        Assert.Equal(made, shell.SelectedSession?.SessionId);
        Assert.False(string.Equals(TypedId.Format(talked.SessionId), made, StringComparison.Ordinal));
        Assert.NotNull(shell.Conversation);
    }

    private static SessionItem Chat(string id) => new(id, "wsp_chats", "active", false, null, "idle", "Chats", WorkspacePath: Chats);
}
