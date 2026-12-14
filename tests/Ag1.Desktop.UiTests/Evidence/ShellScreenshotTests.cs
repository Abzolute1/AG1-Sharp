using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using Microsoft.Data.Sqlite;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The visual evidence of v11's shell behaviour (stage C, 2026-12-03): the sidebar with a running, a waiting and idle sessions in
/// three workspaces; the command palette open, then filtered; the model and access menus opening upward from the composer; the
/// session's menu in the top bar; the list kept and dimmed while the Host is away; and both journal banners. Every step goes
/// through UI Automation patterns (Invoke, Select, Value); nothing types or presses a key, and the window is unseen. The captures
/// are kept in <c>artifacts/ui/v11-stage-c</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class ShellScreenshotTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_sidebar_shows_a_running_a_waiting_and_idle_sessions_in_three_workspaces_on_one_line_each()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await IdleAsync(host, "site", "Write the release notes");
        await IdleAsync(host, "ag1", "Port the tokenizer tests to xUnit v3");
        await IdleAsync(host, "ag1", "Review the journal migration");
        string review = await host.CreateSessionInAsync("ag1", DesktopHost.Script(
            ModelScript.Call(("c1", "complete", """{"summary":"Fixed the error codes.","evidence":[]}""")),
            ModelScript.Say("Waiting for your review.")));
        await host.StartGoalAsync(review, "Fix the parser's error codes", planFirst: false);
        await IdleAsync(host, "notes", "Group the notes by month");

        // The running session's turn runs a long command, which the autonomous mode runs without asking; the Host ends it as it stops.
        string running = await host.CreateSessionInAsync("notes", DesktopHost.Script(
            ModelScript.Call(("c1", "shell", """{"command":"Start-Sleep -Seconds 300"}""")),
            ModelScript.Say("Unused.")));
        await host.SetModeAsync("autonomous");
        _ = host.PromptAsync(running, "Tidy the notes");

        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("Tidy the notes, in notes, Running", StringComparison.Ordinal)), "the running session's row", Ct);
        await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("Fix the parser's error codes, in ag1, Waits for your review", StringComparison.Ordinal)), "the waiting session's row", Ct);
        (await app.ElementAsync("sidebar.session." + review, Ct)).Select();
        Keep(app, "sidebar-three-workspaces");
    }

    [Fact]
    public async Task The_palette_opens_from_the_sidebar_with_sessions_and_commands_and_a_query_narrows_it()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await IdleAsync(host, "notes", "Tidy the notes");
        await IdleAsync(host, "ag1", "Fix the parser's error codes");
        string review = await IdleAsync(host, "ag1", "Review the journal migration");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + review, Ct)).Select();

        (await app.ElementAsync("sidebar.search", Ct)).Invoke();
        Element search = await app.ElementAsync("palette.search", Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Copy the session ID", StringComparison.Ordinal)), "the commands", Ct);
        Keep(app, "palette-open");

        search.SetValue("tidy");
        await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.Name, "Copy the session ID", StringComparison.Ordinal)) && visible.Any(static element => string.Equals(element.Name, "Tidy the notes, notes", StringComparison.Ordinal)), "the query's results", Ct);
        Keep(app, "palette-query");

        search.SetValue("theme");
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Theme: Light", StringComparison.Ordinal)), "the themes", Ct);
        Keep(app, "palette-commands");
    }

    [Fact]
    public async Task The_model_menu_opens_upward_from_the_composer_with_each_model_and_where_it_runs()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await IdleAsync(host, "notes", "Tidy the notes");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Done.", StringComparison.Ordinal)), "the conversation", Ct);

        (await app.ElementAsync("composer.model", Ct)).Invoke();
        await app.ElementAsync("composer.model.manage", Ct);
        Keep(app, "model-menu");
    }

    [Fact]
    public async Task The_access_menu_opens_upward_from_the_composer_with_the_Hosts_levels_in_honest_words()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await IdleAsync(host, "notes", "Tidy the notes");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Done.", StringComparison.Ordinal)), "the conversation", Ct);

        (await app.ElementAsync("composer.access", Ct)).Invoke();
        await app.ElementAsync("composer.access.interactive", Ct);
        // v11, stage D: the autonomous mode is offered under its honest name, never as "Bypass permissions".
        IReadOnlyList<Element> visible = Element.Visible(app.Uia, app.Window);
        Assert.Contains(visible, static element => string.Equals(element.AutomationId, "composer.access.autonomous", StringComparison.Ordinal) && element.Name.StartsWith("Act without asking", StringComparison.Ordinal));
        Assert.DoesNotContain(visible, static element => element.Name.Contains("Bypass", StringComparison.Ordinal));
        Keep(app, "access-menu");
    }

    [Fact]
    public async Task The_sessions_menu_in_the_top_bar_offers_what_the_Host_supports()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await IdleAsync(host, "notes", "Tidy the notes");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        (await app.ElementAsync("session.title", Ct)).Invoke();
        await app.ElementAsync("session.close", Ct);
        await app.ElementAsync("session.open-folder", Ct);
        Keep(app, "title-menu");
    }

    [Fact]
    public async Task A_Host_that_goes_away_leaves_the_list_dimmed_and_says_it_reconnects()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await IdleAsync(host, "notes", "Tidy the notes");
        await IdleAsync(host, "ag1", "Fix the parser's error codes");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Done.", StringComparison.Ordinal)), "the conversation", Ct);

        await host.StopAsync();

        await app.ElementAsync("sidebar.reconnecting", Ct);
        Assert.NotNull(Element.Find(app.Uia, app.Window, "sidebar.session." + session));
        Assert.NotNull(Element.Find(app.Uia, app.Window, "composer.input"));
        Keep(app, "reconnecting");
    }

    [Fact]
    public async Task A_journal_that_recovers_says_saving_is_paused_under_the_top_bar()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await IdleAsync(host, "notes", "Tidy the notes");
        string database = new Ag1.Journal.JournalPaths(host.Options.JournalDirectory).Database;

        // Another connection holds the journal's write lock: the owner's next write fails on its storage, and the Host retries
        // opening the journal until the lock is let go.
        await using var holder = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        await holder.OpenAsync(Ct);
        await using SqliteCommand begin = holder.CreateCommand();
        begin.CommandText = "BEGIN IMMEDIATE;";
        await begin.ExecuteNonQueryAsync(Ct);
        await using DesktopApp app = await LaunchHoldingAsync(host, begin);
        Keep(app, "journal-recovering");

        // Once the lock is let go the Host reopens the journal, says so with journal.recovery_completed, and the banner goes; the
        // Host can then revoke its grants as it stops.
        begin.CommandText = "ROLLBACK;";
        await begin.ExecuteNonQueryAsync(Ct);
        await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.AutomationId, "journal.banner.text", StringComparison.Ordinal)), "the banner gone", Ct);
    }

    /// <summary>
    /// While <paramref name="begin"/> holds the journal's write lock: an owner's write fails on the journal's storage, and the app,
    /// launched then, shows the recovering banner. The lock is let go if anything here fails.
    /// </summary>
    private static async Task<DesktopApp> LaunchHoldingAsync(DesktopHost host, SqliteCommand begin)
    {
        try
        {
            _ = await Assert.ThrowsAsync<HostCallException>(() => host.SetModeAsync("read-only"));
            DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "journal.banner.text", StringComparison.Ordinal) && string.Equals(element.Name, "Saving is paused. Retrying.", StringComparison.Ordinal)), "the recovering banner", Ct);
            return app;
        }
        catch
        {
            begin.CommandText = "ROLLBACK;";
            await begin.ExecuteNonQueryAsync(Ct);
            throw;
        }
    }

    [Fact]
    public async Task A_read_only_journal_says_so_and_how_to_repair_it_with_the_exact_command()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await IdleAsync(host, "notes", "Tidy the notes");
        string database = new Ag1.Journal.JournalPaths(host.Options.JournalDirectory).Database;
        await host.RestartAsync(() => FlipPayloadByte(database, seq: 2));
        try
        {
            await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
            await app.ElementAsync("journal.banner", Ct);
            (await app.ElementAsync("journal.repair", Ct)).Invoke();
            Element command = await app.ElementAsync("journal.repair.command", Ct);
            Assert.StartsWith("ag1s-journal salvage \"", command.Name, StringComparison.Ordinal);
            Keep(app, "journal-read-only");
        }
        finally
        {
            // The journal is put back as it was, so that the Host can revoke its grants as it stops.
            await host.RestartAsync(() => FlipPayloadByte(database, seq: 2));
        }
    }

    /// <summary>A session in the workspace <paramref name="workspace"/> whose one turn, <paramref name="prompt"/>, has ended.</summary>
    private static async Task<string> IdleAsync(DesktopHost host, string workspace, string prompt)
    {
        string session = await host.CreateSessionInAsync(workspace, DesktopHost.Script(ModelScript.Say("Done.")));
        await host.PromptAsync(session, prompt);
        return session;
    }

    /// <summary>Changes one bit of one stored payload of a closed journal, as a disk fault would; done twice, it is undone.</summary>
    private static void FlipPayloadByte(string database, long seq)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        connection.Open();
        byte[] payload;
        using (var read = new SqliteCommand("SELECT payload FROM events WHERE seq = $seq;", connection))
        {
            read.Parameters.AddWithValue("$seq", seq);
            payload = (byte[])read.ExecuteScalar()!;
        }

        payload[0] ^= 0x01;
        using var write = new SqliteCommand("UPDATE events SET payload = $payload WHERE seq = $seq;", connection);
        write.Parameters.AddWithValue("$payload", payload);
        write.Parameters.AddWithValue("$seq", seq);
        Assert.Equal(1, write.ExecuteNonQuery());
    }

    private static WindowCapture Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "v11-stage-c");
        Directory.CreateDirectory(directory);
        capture.Save(Path.Combine(directory, name + ".png"));
        return capture;
    }
}
