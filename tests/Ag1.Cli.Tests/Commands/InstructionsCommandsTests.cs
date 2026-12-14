using Ag1.Cli.Commands;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// Project instructions in <c>ag1s</c> (2026-12-10): a run says under its first line which file the model is given and how large it is;
/// <c>ag1s context explain</c> names the file each request was sent with and where that changed; <c>ag1s context instructions</c> shows the
/// setting, and with <c>on</c> or <c>off</c> changes it.
/// </summary>
public sealed class InstructionsCommandsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_run_says_which_file_the_model_is_given_under_its_first_line()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "AGENTS.md"), "Use pnpm.\n", Ct);
        await bench.GrantAsync(root);
        string transcript = Path.Combine(bench.NewDirectory("inputs"), "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(ModelScript.Say("Done.")), Ct);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await RunTests.AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--prompt", "Hello.", "--transcript", transcript);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains("AG1 Sharp 9.9.9", terminal.Errors[0], StringComparison.Ordinal);
        Assert.Equal("Project instructions: AGENTS.md, 10 bytes.", terminal.Errors[1]);
    }

    [Fact]
    public void The_line_says_when_the_model_is_given_part_of_the_file_or_none_of_it()
    {
        Assert.Equal("Project instructions: CLAUDE.md, 20,000 bytes; the model is given its first 12,200 and reads the rest when it needs it.", InstructionsWords.Line(new InstructionsBody("CLAUDE.md", 20_000, 12_200)));
        Assert.Equal("Project instructions: AGENTS.md is not given to the model: it is not UTF-8 text.", InstructionsWords.Line(new InstructionsBody("AGENTS.md", 40, 0, "it is not UTF-8 text")));
    }

    [Fact]
    public async Task Explain_names_the_file_each_request_was_sent_with_and_where_it_changed()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        string folder = bench.NewDirectory("project");
        await File.WriteAllTextAsync(Path.Combine(folder, "AGENTS.md"), "Use pnpm.\n", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(folder);
        SessionId session = (await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("One."), ModelScript.Say("Two.")))).SessionId;
        await owner.PromptAsync(session, "first");
        File.Delete(Path.Combine(folder, "AGENTS.md"));
        await owner.PromptAsync(session, "second");

        ScriptedTerminal all = ScriptedTerminal.ApprovingHostControl();
        ScriptedTerminal one = ScriptedTerminal.ApprovingHostControl();
        await RunTests.AgAsync(bench, all, offline: true, "context", "explain", "--session", session.ToString());
        await RunTests.AgAsync(bench, one, offline: true, "context", "explain", "--session", session.ToString(), "--request", "1");

        Assert.Contains("\nproject instructions from here on: AGENTS.md, 10 bytes, text sha256:", all.Output, StringComparison.Ordinal);
        Assert.Contains("\nproject instructions from here on: none\n2  trn_", all.Output, StringComparison.Ordinal);
        Assert.Contains("\nproject instructions: AGENTS.md, 10 bytes, text sha256:", one.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_setting_is_shown_turned_off_and_turned_on_again()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int shown, ScriptedTerminal before) = await AgAsync(bench, "context", "instructions");
        (int off, ScriptedTerminal turnedOff) = await AgAsync(bench, "context", "instructions", "off");
        (int on, ScriptedTerminal turnedOn) = await AgAsync(bench, "context", "instructions", "on");
        (int wrong, _) = await AgAsync(bench, "context", "instructions", "maybe");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Usage), (shown, off, on, wrong));
        Assert.StartsWith("Project instructions are on:", before.Output, StringComparison.Ordinal);
        Assert.StartsWith("Project instructions are off:", turnedOff.Output, StringComparison.Ordinal);
        Assert.StartsWith("Project instructions are on:", turnedOn.Output, StringComparison.Ordinal);
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
