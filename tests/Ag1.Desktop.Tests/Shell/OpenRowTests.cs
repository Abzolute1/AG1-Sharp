using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The sidebar's one open row (the owner's screenshot of 2026-12-03, where New session and two older chats looked selected at once):
/// the selected look is <see cref="SessionRow.IsOpen"/>, true of the open session's row and of no other, however the rows are opened,
/// made, moved between groups or listed again; none while no session is open or the open one is not listed.
/// </summary>
public sealed class OpenRowTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Exactly_one_row_reads_as_open_however_the_rows_move_and_a_row_made_for_the_open_session_reads_as_open_at_once()
    {
        var grouped = new SessionGroups();
        SessionItem[] listed = [Item("ses_1", "notes"), Item("ses_2", "ag1"), Item("ses_3", "notes")];
        grouped.Reconcile(listed, Now);

        grouped.Open("ses_1");
        Assert.Equal(["ses_1"], OpenRows(grouped));
        grouped.Open("ses_3");
        Assert.Equal(["ses_3"], OpenRows(grouped));

        // Pinned, it moves to another group; a new session takes the top; the open row is still the only one.
        grouped.Reconcile([listed[0], listed[1], listed[2] with { Labels = SessionLabels.None with { Pinned = true } }, Item("ses_4", "notes")], Now);
        Assert.Equal(["ses_3"], OpenRows(grouped));
        Assert.Equal("Pinned", grouped.Groups[0].Name);

        // The open session leaves the list, then comes back: its new row reads as open from the start.
        grouped.Reconcile([listed[0], listed[1]], Now);
        Assert.Empty(OpenRows(grouped));
        grouped.Reconcile([listed[0], listed[1], listed[2]], Now);
        Assert.Equal(["ses_3"], OpenRows(grouped));

        grouped.Open(null);
        Assert.Empty(OpenRows(grouped));
        grouped.Open("ses_9");
        Assert.Empty(OpenRows(grouped));
    }

    [Fact]
    public async Task Against_the_Host_only_the_open_sessions_row_reads_as_open_as_sessions_are_opened_made_and_pinned()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody notes = await owner.GrantAsync(bench.NewDirectory("open-notes"));
        SessionInfoBody first = await owner.CreateSessionAsync(notes.WorkspaceId, HostBench.Script());
        SessionInfoBody second = await owner.CreateSessionAsync(notes.WorkspaceId, HostBench.Script());
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        var nav = new Navigation(shell);
        string firstId = TypedId.Format(first.SessionId);
        string secondId = TypedId.Format(second.SessionId);
        Assert.Empty(ui.Read(() => OpenRows(shell.Groups)));

        nav.Open(ui.Read(() => shell.Sessions.Single(session => string.Equals(session.SessionId, firstId, StringComparison.Ordinal))));
        Assert.Equal([firstId], ui.Read(() => OpenRows(shell.Groups)));
        nav.Open(ui.Read(() => shell.Sessions.Single(session => string.Equals(session.SessionId, secondId, StringComparison.Ordinal))));
        Assert.Equal([secondId], ui.Read(() => OpenRows(shell.Groups)));

        // The Host adds a session and the list is read again; then the first is pinned and moves to the top.
        await owner.CreateSessionAsync(notes.WorkspaceId, HostBench.Script());
        await InlineUi.UntilAsync(shell, view => view.Sessions.Count == 3, Ct);
        Assert.True(await shell.Care.PinAsync(firstId, pinned: true));
        await InlineUi.UntilAsync(shell, view => view.Sessions.Any(session => string.Equals(session.SessionId, firstId, StringComparison.Ordinal) && session.Facts.Pinned), Ct);
        Assert.Equal([secondId], ui.Read(() => OpenRows(shell.Groups)));
        Assert.Equal(secondId, shell.SelectedSession?.SessionId);

        nav.Back();
        Assert.Equal([firstId], ui.Read(() => OpenRows(shell.Groups)));
        shell.SelectedSession = null;
        Assert.Empty(ui.Read(() => OpenRows(shell.Groups)));
    }

    private static string[] OpenRows(SessionGroups grouped) => [.. grouped.Rows.Where(static row => row.IsOpen).Select(static row => row.SessionId)];

    private static SessionItem Item(string id, string workspace) =>
        new(id, "wsp_" + workspace, "active", Tainted: false, Mode: null, Run: "idle", WorkspaceName: workspace);
}
