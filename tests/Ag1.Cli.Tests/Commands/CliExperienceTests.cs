using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// The command line as a newcomer meets it (audit 2026-12-02, P12): 'ag1s' alone chats in the folder it is typed in, the help reads
/// by task with examples, a turn can be left running with '--detach' and stopped later (P7), and the owner's housekeeping of
/// sessions has a verb each.
/// </summary>
public sealed class CliExperienceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_help_is_grouped_by_task_with_examples_and_the_exit_codes()
    {
        var terminal = new ScriptedTerminal();

        int exit = await CliApp.RunAsync(new CliContext(terminal, new BenchConnector(pipeName: null), Offline: false, "9.9.9", TimeProvider.System), ["--help"], Ct);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.StartsWith("AG1 Sharp 9.9.9: a coding agent", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("\nStart\n  ag1s                                   Chat in the current folder.", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("\nFollow your sessions\n", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("ag1s session stop <session>", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("Exit codes: 0 done, 1 failed, 2 the command line was wrong", terminal.Output, StringComparison.Ordinal);
        Assert.Empty(terminal.Errors);
    }

    [Fact]
    public async Task Ag1s_alone_without_a_console_shows_the_help_and_starts_nothing()
    {
        var terminal = new ScriptedTerminal();
        var connector = new BenchConnector(pipeName: null);

        int exit = await CliApp.RunAsync(new CliContext(terminal, connector, Offline: false, "9.9.9", TimeProvider.System), [], Ct);

        Assert.Equal(ExitCodes.Usage, exit);
        Assert.Contains("Chat in the current folder", terminal.Output, StringComparison.Ordinal);
        Assert.Empty(connector.StartRequests);
    }

    [Fact]
    public async Task Ag1s_alone_at_a_console_chats_in_the_folder_it_was_typed_in_and_says_so_in_one_line()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string folder = bench.NewDirectory("project");
        await bench.GrantAsync(folder);
        var terminal = new ScriptedTerminal { IsInteractive = true };
        terminal.Lines.Enqueue(string.Empty);

        int exit = await CliApp.RunAsync(new CliContext(terminal, new BenchConnector(bench.Options.PipeName), Offline: true, "9.9.9", TimeProvider.System, Folder: folder), [], Ct);

        Assert.Equal(ExitCodes.Success, exit);
        string said = Assert.Single(terminal.Errors);
        Assert.Contains($"chatting in {folder}", said, StringComparison.Ordinal);
        Assert.EndsWith("an empty line ends the chat", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_detached_turn_runs_on_after_the_command_ends_until_session_stop_stops_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        TestClient owner = await bench.ConnectAsync();
        await owner.SetModeAsync("autonomous");
        string transcript = Path.Combine(bench.NewDirectory("inputs"), "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(
            ModelScript.Call(("c1", "shell", """{"command":"Set-Content -LiteralPath started.txt -Value x; Start-Sleep -Seconds 300"}""")),
            ModelScript.Say("Stopped.")), Ct);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await RunTests.AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--prompt", "Wait.", "--transcript", transcript, "--detach");
        string session = terminal.Output.Split("  ")[1].Trim();
        await HostBench.FileCreatedAsync(root, "started.txt");
        var listing = new ScriptedTerminal { IsInteractive = true };
        await RunTests.AgAsync(bench, listing, offline: true, "session", "list");
        await using TestClient watcher = await bench.ConnectAsync();
        Task ended = watcher.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, stored => string.Equals(stored.Type, EventTypes.TurnEnded, StringComparison.Ordinal) && stored.Stream.EndsWith(session, StringComparison.Ordinal));
        await watcher.SubscribeAsync(fromSeq: 1);
        var stopping = new ScriptedTerminal { IsInteractive = true };
        int stopped = await RunTests.AgAsync(bench, stopping, offline: true, "session", "stop", session);
        await ended.WaitAsync(TimeSpan.FromSeconds(60), Ct);

        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (exit, stopped));
        Assert.StartsWith("started  ses_", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("'ag1s session stop ", terminal.Errors[^1], StringComparison.Ordinal);
        Assert.Contains("a turn is running", listing.Output, StringComparison.Ordinal);
        Assert.Equal($"stopping  {session}\n", stopping.Output);
        Assert.Equal(TurnOutcome.Cancelled, (await bench.EventsAsync()).OfType<TurnEnded>().Single().Outcome);
    }

    [Fact]
    public async Task A_session_is_renamed_pinned_archived_restored_and_deleted_from_the_command_line()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        string session = (await owner.CreateSessionAsync(workspace.WorkspaceId, null)).SessionId.ToString();

        (int renamed, ScriptedTerminal rename) = await AgAsync(bench, "session", "rename", session, "Release notes");
        (int pinned, _) = await AgAsync(bench, "session", "pin", session);
        (_, ScriptedTerminal listed) = await AgAsync(bench, "session", "list");
        (int archived, _) = await AgAsync(bench, "session", "archive", session);
        (_, ScriptedTerminal hidden) = await AgAsync(bench, "session", "list");
        (_, ScriptedTerminal all) = await AgAsync(bench, "session", "list", "--all");
        (int restored, _) = await AgAsync(bench, "session", "restore", session);
        (int deleted, ScriptedTerminal delete) = await AgAsync(bench, "session", "delete", session);
        (int again, ScriptedTerminal twice) = await AgAsync(bench, "session", "delete", session);

        Assert.Equal((0, 0, 0, 0, 0, 1), (renamed, pinned, archived, restored, deleted, again));
        Assert.Equal($"renamed  {session}\n", rename.Output);
        Assert.Contains($"{session}  active     Release notes  pinned", listed.Output, StringComparison.Ordinal);
        Assert.Equal(string.Empty, hidden.Output);
        Assert.Contains("'ag1s session list --all'", Assert.Single(hidden.Errors), StringComparison.Ordinal);
        Assert.Contains("archived", all.Output, StringComparison.Ordinal);
        Assert.Equal($"deleted  {session}\n", delete.Output);
        Assert.Contains("journal keeps the record", Assert.Single(delete.Errors), StringComparison.Ordinal);
        Assert.Contains("was deleted", Assert.Single(twice.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Retention_is_shown_set_and_set_back_and_removes_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int shown, ScriptedTerminal byDefault) = await AgAsync(bench, "session", "retention");
        (int set, ScriptedTerminal thirty) = await AgAsync(bench, "session", "retention", "--keep-days", "30");
        (int both, _) = await AgAsync(bench, "session", "retention", "--keep-days", "30", "--keep-all");
        (int back, ScriptedTerminal everything) = await AgAsync(bench, "session", "retention", "--keep-all");

        Assert.Equal((0, 0, 2, 0), (shown, set, both, back));
        Assert.Equal("keep      everything\n", byDefault.Output);
        Assert.Contains("Nothing is removed", Assert.Single(byDefault.Errors), StringComparison.Ordinal);
        Assert.Equal("keep      closed sessions 30 days after their last use\n", thirty.Output);
        Assert.Contains("dry run", Assert.Single(thirty.Errors), StringComparison.Ordinal);
        Assert.Equal("keep      everything\n", everything.Output);
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        var terminal = new ScriptedTerminal { IsInteractive = true };
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
