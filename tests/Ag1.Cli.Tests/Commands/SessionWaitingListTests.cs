using Ag1.Cli.Commands;
using Ag1.Cli.Json;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s session list</c> says what of a session waits for the owner (2026-12-11, after the trial of session ses_01a2640f…, where the
/// "Plan first" card waited and the list said <c>asking: false</c>), in its text and in <c>--json</c>.
/// </summary>
public sealed class SessionWaitingListTests
{
    private static readonly SessionId Session = new(5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_harness_offer_a_run_leaves_waiting_is_listed_in_the_text_and_the_json()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        await File.WriteAllTextAsync(Path.Combine(root, "SPEC.md"), string.Concat(Enumerable.Repeat("rule\n", 450)), Ct);
        string transcript = Path.Combine(bench.NewDirectory("inputs"), "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(ModelScript.Say("Working.")), Ct);
        int ran = await RunTests.AgAsync(bench, new ScriptedTerminal { IsInteractive = true }, offline: true, "run", "--workspace", root, "--goal", "Build what SPEC.md says", "--spec", "SPEC.md", "--transcript", transcript);

        var text = new ScriptedTerminal();
        var json = new ScriptedTerminal();
        int listed = await RunTests.AgAsync(bench, text, offline: true, "session", "list");
        int listedJson = await RunTests.AgAsync(bench, json, offline: true, "session", "list", "--json");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (ran, listed, listedJson));
        Assert.Contains("  an offer waits for an answer: ", text.Output, StringComparison.Ordinal);
        Assert.Contains("\"waiting\":\"planOffer\",\"waitingFor\":\"", json.Output, StringComparison.Ordinal);
        Assert.Contains("\"asking\":false", json.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SessionWaiting.Plan, "Build the store", SessionRunStates.NeedsApproval, "  a question waits for an answer (a plan to accept or reject: Build the store; ag1s plan show ses_00000000000000000000000000000005)")]
    [InlineData(SessionWaiting.Approval, "write", SessionRunStates.NeedsApproval, "  a question waits for an answer (to run or not: write)")]
    [InlineData(SessionWaiting.PlanOffer, "This goal is large: plan it first?", SessionRunStates.Idle, "  an offer waits for an answer: This goal is large: plan it first?")]
    [InlineData(SessionWaiting.Decision, "Install the update now?", SessionRunStates.Idle, "  a decision card waits for an answer: Install the update now?")]
    public void Each_kind_of_waiting_reads_on_the_line_and_in_the_json(string waiting, string what, string run, string note)
    {
        var one = new SessionInfoBody(Session, new WorkspaceId(1), "active", false, Run: run, Title: "Tidy the notes", Waiting: waiting, WaitingFor: what);

        Assert.Equal("ses_00000000000000000000000000000005  active     Tidy the notes" + note, SessionCommands.Line(one, null));
        JsonDocuments.Session mapped = JsonMapping.Session(one, null);
        Assert.Equal((waiting, what), (mapped.Waiting, mapped.WaitingFor));
    }

    [Fact]
    public void A_session_from_a_host_that_does_not_say_reads_as_before()
    {
        var one = new SessionInfoBody(Session, new WorkspaceId(1), "active", false, Run: SessionRunStates.NeedsApproval, Title: "Tidy the notes");

        Assert.Equal("ses_00000000000000000000000000000005  active     Tidy the notes  a question waits for an answer", SessionCommands.Line(one, null));
        Assert.Equal((null, null), (JsonMapping.Session(one, null).Waiting, JsonMapping.Session(one, null).WaitingFor));
    }
}
