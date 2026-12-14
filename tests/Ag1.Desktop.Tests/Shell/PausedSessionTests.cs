using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// A session the background service paused because it or the app closed (the owner's screenshot of 2026-12-03, "Suspended · 2 days"):
/// opening it continues it through <c>session.resume</c>, with no question; a refusal is said in plain words with the way to try again;
/// and nothing a person reads says "suspended", "tainted" or "untrusted input".
/// </summary>
public sealed class PausedSessionTests
{
    private const string Id = "ses_0000000000000000000000000000000a";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_session_paused_by_a_restart_continues_when_it_is_opened()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory("paused"));

        // Only a session with work in flight is paused by a restart (revision 145): this one was mid-turn when its Host crashed.
        SessionInfoBody session = await bench.SessionLeftMidTurnByACrashAsync(owner, workspace.WorkspaceId);
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        SessionItem paused = Assert.Single(ui.Read(() => shell.Sessions.ToArray()));
        Assert.Equal((true, "Paused when the app closed"), (paused.IsPaused, paused.StateWords));

        shell.SelectedSession = paused;

        await InlineUi.UntilAsync(shell, view => view.Sessions is [{ IsPaused: false }], Ct);
        SessionItem continued = Assert.Single(ui.Read(() => shell.Sessions.ToArray()));
        Assert.Equal(("active", "Idle", TypedId.Format(session.SessionId)), (continued.State, continued.StateWords, shell.SelectedSession?.SessionId));
        Assert.Null(shell.Care.Notice);
    }

    [Fact]
    public async Task With_a_scripted_Host_that_refuses_a_refused_continue_is_said_in_plain_words()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script
            .Answer<SessionRefBody, SessionInfoBody>(UiMethods.SessionResume, static _ => throw new HostCallException("AG1-POL-002", "Its folder is no longer granted.")));
        var care = new SessionCare(() => host.Connection, new InlineUi(), static () => { });

        Assert.False(await care.ResumeAsync(Id));

        Assert.Equal("This session was paused when the app closed and could not continue. Its folder is no longer granted.", care.Notice);
        Assert.Equal(Id, TypedId.Format(Assert.Single(host.Bodies<SessionRefBody>(UiMethods.SessionResume)).SessionId));
    }

    [Fact]
    public void Every_state_a_person_reads_is_said_plainly_and_content_from_outside_the_folder_is_one_quiet_line()
    {
        var item = new SessionItem(Id, "wsp_a", "suspended", Tainted: true, Mode: null, Run: "idle", WorkspaceName: "notes", Heading: "Tidy the notes");
        var row = new SessionRow(item, DateTimeOffset.UnixEpoch);
        var overview = new SessionOverview();

        overview.Show(item, [], inUse: null, string.Empty, task: null, lastContext: null);

        string[] read = [item.StateWords, item.StateLine, item.AccessibleName, row.AccessibleName, overview.StateWords, overview.Trust, overview.AccessibleName, PaletteEntry.Of(item).AccessibleName, TrayWords.Of([item])];
        Assert.Equal(("Paused when the app closed", "This session has taken in content from outside its folder."), (overview.StateWords, overview.Trust));
        Assert.Equal("Tidy the notes, in notes, Paused when the app closed", row.AccessibleName);
        foreach (string words in read)
        {
            Assert.DoesNotContain("uspended", words, StringComparison.Ordinal);
            Assert.DoesNotContain("ntrusted", words, StringComparison.Ordinal);
            Assert.DoesNotContain("ainted", words, StringComparison.Ordinal);
        }

        overview.Show(item with { Tainted = false, State = "active" }, [], inUse: null, string.Empty, task: null, lastContext: null);
        Assert.Equal(("Idle", string.Empty, false), (overview.StateWords, overview.Trust, overview.Untrusted));
    }
}
