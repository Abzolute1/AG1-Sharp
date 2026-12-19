using Ag1.Cli.Commands;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary><c>ag1s session read</c> (row D-P8-125; results and durations of 2026-12-10): what one turn prints, and a call's result.</summary>
public sealed class SessionReadTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void An_update_follows_its_calls_and_precedes_the_next_answer_in_both_views()
    {
        var call = new ConversationCallBody("check", "ls", "Listed files", "{}", "done", null);
        var first = new ConversationAnswerBody(1, "Checking.", false, string.Empty, false, ["ls"], default, 100, 8, 50, [call]) { Steering = "Status please.\x1b[2J" };
        var second = new ConversationAnswerBody(2, "All done.", false, string.Empty, false, [], default, 130, 5, 100);
        var turn = new ConversationTurnBody(new TurnId(7), 31, "Check this.", false, [first, second]);
        string printed = SessionCommands.Transcript(turn);
        Assert.Contains("--- user update after request 1\nStatus please.", printed, StringComparison.Ordinal);
        Assert.DoesNotContain('\x1b', printed);
        Assert.True(printed.IndexOf("--- call ls", StringComparison.Ordinal) < printed.IndexOf("--- user update", StringComparison.Ordinal));
        Assert.True(printed.IndexOf("--- user update", StringComparison.Ordinal) < printed.IndexOf("--- assistant, request 2", StringComparison.Ordinal));
        Json.JsonDocuments.Turn read = Json.JsonMapping.Turn(turn, null);
        Assert.Equal(first.Steering, read.Answers[0].Steering);
        Assert.Null(read.Answers[1].Steering);
    }

    [Fact]
    public void A_turn_prints_its_prompt_each_answers_reasoning_and_words_and_each_call_cleaned_for_the_terminal()
    {
        var call = new ConversationCallBody("call_1", "write", "Wrote Weapon.js", """{"path":"Weapon.js"}""", "completed", "42 lines");
        var first = new ConversationAnswerBody(1, "I will write the weapon.", false, "The weapon needs a muzzle flash.\nKeep it small.", false, ["write"], default, 1200, 80, 900, [call]);
        var second = new ConversationAnswerBody(2, "Done.\x1b[2J", false, string.Empty, false, [], default, 1300, 5, 100);
        var turn = new ConversationTurnBody(new TurnId(7), 31, "Build the weapon.", false, [first, second]);

        string printed = SessionCommands.Transcript(turn);

        Assert.StartsWith("=== turn " + turn.TurnId + "  seq 31  open\n--- user\nBuild the weapon.\n\n", printed, StringComparison.Ordinal);
        Assert.Contains("--- reasoning, request 1\nThe weapon needs a muzzle flash.\nKeep it small.\n\n", printed, StringComparison.Ordinal);
        Assert.Contains("--- assistant, request 1, 1200 tokens in, 80 out, 900 ms\nI will write the weapon.\n\n", printed, StringComparison.Ordinal);
        Assert.Contains("--- call write, completed: Wrote Weapon.js\n{\"path\":\"Weapon.js\"}\n42 lines\n\n", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("reasoning, request 2", printed, StringComparison.Ordinal);
        Assert.Contains("--- assistant, request 2, 1300 tokens in, 5 out, 100 ms\nDone.", printed, StringComparison.Ordinal);
        Assert.DoesNotContain('\x1b', printed);
    }

    [Fact]
    public void A_turn_says_how_long_it_and_each_call_took_an_answer_without_words_keeps_its_line_and_a_full_rights_run_is_named()
    {
        var replayed = new ConversationCallBody("c1", "shell", "Remove-Item x", """{"command":"Remove-Item x"}""", CallOutcomes.Failed, "Access denied (AG1-TOL-003)", Operation: new OperationId(3)) { ElapsedMs = 2_300, FullRights = true, ErrorCode = "AG1-TOL-003" };
        var coded = new ConversationCallBody("c2", "read", "a.txt", """{"path":"a.txt"}""", CallOutcomes.Failed, "Not there") { ElapsedMs = 40, ErrorCode = "AG1-TOL-007" };
        var silent = new ConversationAnswerBody(1, string.Empty, false, string.Empty, false, ["shell", "read"], default, 500, 20, 61_000, [replayed, coded]);
        var turn = new ConversationTurnBody(new TurnId(8), 40, "Clean up.", false, [silent], Ag1.Contracts.Events.TurnOutcome.EndTurn, 90, 4_000_000) { GoalTurn = 2 };

        string printed = SessionRead.Transcript(turn, new Dictionary<string, string>(StringComparer.Ordinal) { [SessionRead.ResultKey(1, "c1")] = "result of call c1, 12 characters\nexitCode: 5" });

        Assert.StartsWith("=== turn " + turn.TurnId + "  seq 40  EndTurn  1 h 06 min  goal turn 2\n", printed, StringComparison.Ordinal);
        Assert.Contains("--- assistant, request 1, 500 tokens in, 20 out, 1 min 01 s\n--- call shell, failed after 2.3 s: Remove-Item x\n", printed, StringComparison.Ordinal);
        Assert.Contains("Access denied (AG1-TOL-003)\n" + SessionRead.FullRightsNote + "\n\n--- result of call c1, 12 characters\nexitCode: 5\n\n", printed, StringComparison.Ordinal);
        Assert.Contains("--- call read, failed after 40 ms: a.txt\n{\"path\":\"a.txt\"}\nNot there\nerror code AG1-TOL-007\n\n", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("error code AG1-TOL-003", printed, StringComparison.Ordinal);
    }

    [Fact]
    public void A_result_is_shown_member_by_member_and_a_long_one_by_its_start_and_end_with_the_cut_stated()
    {
        string rendered = CallResults.Render("""{"exitCode":1,"tail":"line one\r\nline two\n","timedOut":false,"files":["a","b"]}""");
        string lines = string.Join('\n', Enumerable.Range(1, 1_000).Select(static n => "line " + n));
        string bounded = CallResults.Bounded(lines, "'more'");

        Assert.Equal("exitCode: 1\ntail:\nline one\nline two\ntimedOut: false\nfiles: [\"a\",\"b\"]", rendered);
        Assert.Equal("not json {", CallResults.Render("not json {"));
        Assert.Equal("short", CallResults.Bounded("short", "'more'"));
        Assert.StartsWith("line 1\nline 2\n", bounded, StringComparison.Ordinal);
        Assert.EndsWith("line 999\nline 1000", bounded, StringComparison.Ordinal);
        Assert.Matches(@"\n\[\.\.\. [\d,]+ characters cut here; 'more' prints all of it \.\.\.\]\nline \d+\n", bounded);
        Assert.True(bounded.Length < CallResults.Head + CallResults.Tail + 200);
    }

    [Fact]
    public async Task Results_follow_their_calls_and_one_result_is_printed_whole()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "alpha\nbeta\n", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionId session = (await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")), ModelScript.Say("Read.")))).SessionId;
        await owner.PromptAsync(session, "read the notes");

        (int plain, ScriptedTerminal without) = await AgAsync(bench, "session", "read", session.ToString());
        (int shown, ScriptedTerminal with) = await AgAsync(bench, "session", "read", session.ToString(), "--results");
        (int one, ScriptedTerminal whole) = await AgAsync(bench, "session", "read", session.ToString(), "--result", "c1");
        (int missing, ScriptedTerminal none) = await AgAsync(bench, "session", "read", session.ToString(), "--result", "c9");
        (int lone, _) = await AgAsync(bench, "session", "read", session.ToString(), "--turn", new TurnId(1).ToString());

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (plain, shown, one));
        Assert.Matches(@"--- call read, done after \d[^:]*: notes\.txt\n", without.Output);
        Assert.DoesNotContain("--- result of call", without.Output, StringComparison.Ordinal);
        Assert.Matches(@"--- result of call c1, [\d,]+ characters\n(.|\n)*alpha", with.Output);
        Assert.Matches(@"^=== result of call c1  read  done  turn trn_\w+  request 1  [\d,]+ characters\n--- result\n", whole.Output);
        Assert.Contains("alpha", whole.Output, StringComparison.Ordinal);
        Assert.Equal((ExitCodes.Failure, ExitCodes.Usage), (missing, lone));
        Assert.Contains("has no tool call 'c9'", Assert.Single(none.Errors), StringComparison.Ordinal);
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
