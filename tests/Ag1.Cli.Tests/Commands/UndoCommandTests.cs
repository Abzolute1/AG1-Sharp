using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s undo &lt;opn_id&gt;</c> (design spec P4.4 contract 18; plan revision 50, U7): it shows the change, answers
/// its question from the offline script, says what it did, and says why when a change cannot be undone.
/// </summary>
public sealed class UndoCommandTests
{
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Undo_answers_its_question_restores_the_file_and_refuses_a_second_time()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(
            UiMethods.SessionCreate,
            new SessionCreateBody((await bench.Grants.ListAsync(Ct))[0].WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("Done.")), "autonomous"));
        await owner.PromptAsync(session.SessionId, "Write it.");
        OperationId write = (await bench.EventsAsync()).OfType<OpProposed>().Single(static proposed => string.Equals(proposed.Kind, "write", StringComparison.Ordinal)).OperationId;
        string answers = Path.Combine(bench.NewDirectory("inputs"), "a.txt");
        await File.WriteAllTextAsync(answers, "approve\n", Ct);
        var first = new ScriptedTerminal { IsInteractive = true };
        var second = new ScriptedTerminal { IsInteractive = true };
        var usage = new ScriptedTerminal { IsInteractive = true };

        int undone = await RunTests.AgAsync(bench, first, offline: true, "undo", write.ToString(), "--approve-script", answers);
        int again = await RunTests.AgAsync(bench, second, offline: true, "undo", write.ToString(), "--approve-script", answers);
        int notAnId = await RunTests.AgAsync(bench, usage, offline: true, "undo", "out.txt");

        Assert.Equal((ExitCodes.Success, ExitCodes.Failure, ExitCodes.Usage), (undone, again, notAnId));
        Assert.Contains($"undid {write} of {session.SessionId}: the file is as it was before the change\n", first.Output, StringComparison.Ordinal);
        Assert.Contains("out.txt", first.Output, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(root, "out.txt")));
        Assert.Contains("undone once already", string.Join('\n', second.Errors), StringComparison.Ordinal);
        Assert.Contains("that is not an operation id", string.Join('\n', usage.Errors), StringComparison.Ordinal);
        Assert.Single((await bench.EventsAsync()).OfType<UndoCompleted>());
    }

    [Fact]
    public async Task In_interactive_mode_the_script_answers_the_undo_and_then_its_write()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        await File.WriteAllTextAsync(Path.Combine(root, "out.txt"), "old\n", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();

        // Interactive is Locked down since the access levels of 2026-12-03, and no longer the default: chosen here.
        await owner.SetModeAsync("locked-down");
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(Ct))[0].WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "write", Replace)), ModelScript.Say("Done.")));
        await owner.PromptAsync(session.SessionId, "Write it.");
        OperationId write = (await bench.EventsAsync()).OfType<OpProposed>().Single(static proposed => string.Equals(proposed.Kind, "write", StringComparison.Ordinal)).OperationId;
        string answers = Path.Combine(bench.NewDirectory("inputs"), "a.txt");
        await File.WriteAllTextAsync(answers, "approve\napprove\n", Ct);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        // Only the command line attends the session now, so only its script can answer the write's question.
        await owner.DisposeAsync();
        int undone = await RunTests.AgAsync(bench, terminal, offline: true, "undo", write.ToString(), "--approve-script", answers);

        Assert.Equal(ExitCodes.Success, undone);
        Assert.Equal("old\n", await File.ReadAllTextAsync(Path.Combine(root, "out.txt"), Ct));
        Assert.Contains("you are asked again for the write itself", terminal.Output, StringComparison.Ordinal);
        Assert.Single((await bench.EventsAsync()).OfType<UndoCompleted>());
    }

    private static string Replace => "{\"path\":\"out.txt\",\"content\":\"new\\n\",\"expectedSha256\":\"" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("old\n"u8)) + "\"}";
}
