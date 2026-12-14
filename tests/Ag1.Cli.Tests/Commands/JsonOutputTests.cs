using System.Text.Json;
using Ag1.Cli.Commands;
using Ag1.Cli.Json;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>--json</c> (2026-12-10) on <c>session list</c>, <c>session read</c>, <c>session timeline</c>, <c>usage</c> and <c>context explain</c>:
/// each document's member names, written out whole so that a rename fails here, and each command's stdout one JSON document on one line.
/// </summary>
public sealed class JsonOutputTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 10, 21, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_session_its_goal_and_its_turns_are_written_under_these_names()
    {
        var info = new SessionInfoBody(new SessionId(5), new WorkspaceId(1), "active", false, "standard", SessionRunStates.Stalled, "Tidy the notes", Pinned: true, Goal: "stalled");
        JsonDocuments.Session session = JsonMapping.Session(info, "noProgress");
        var call = new ConversationCallBody("c1", "ls", ".", "{}", "failed", "not found (AG1-TLS-004)", ElapsedMs: 12, FullRights: true, ErrorCode: "AG1-TLS-004");
        var answer = new ConversationAnswerBody(1, "Listing.", false, string.Empty, false, ["ls"], Contracts.Model.StopReason.ToolUse, 900, 40, 1_200, [call]);
        var turn = new ConversationTurnBody(new TurnId(7), 31, "list it", false, [answer], Contracts.Events.TurnOutcome.EndTurn, 40, 2_500, StartedUtc: At, GoalTurn: 2);
        var results = new Dictionary<string, JsonDocuments.Result>(StringComparer.Ordinal) { [SessionRead.ResultKey(1, "c1")] = JsonMapping.Result(5, "{\"a\"}", whole: true) };

        string list = JsonSerializer.Serialize(new JsonDocuments.SessionList(CliJson.Version, [session]), CliJsonContext.Default.SessionList);
        string read = JsonSerializer.Serialize(new JsonDocuments.SessionRead(CliJson.Version, null, [JsonMapping.Turn(turn, results)], 31), CliJsonContext.Default.SessionRead);

        Assert.Equal(
            "{\"version\":1,\"sessions\":[{\"sessionId\":\"ses_00000000000000000000000000000005\",\"workspaceId\":\"" + new WorkspaceId(1) + "\",\"state\":\"active\",\"title\":\"Tidy the notes\","
            + "\"mode\":\"standard\",\"run\":\"stalled\",\"busy\":false,\"asking\":false,\"pinned\":true,\"archived\":false,\"tainted\":false,"
            + "\"goal\":{\"phase\":\"stalled\",\"state\":\"stalled\",\"words\":\"stalled: no progress in three turns in a row; \\u0027ag1s goal resume ses_00000000000000000000000000000005\\u0027 goes on\",\"stallReason\":\"noProgress\"},"
            + "\"line\":\"ses_00000000000000000000000000000005  active     Tidy the notes  pinned  standard  goal stalled: no progress in three turns in a row; \\u0027ag1s goal resume ses_00000000000000000000000000000005\\u0027 goes on\"}]}",
            list);
        Assert.Equal(
            "{\"version\":1,\"turns\":[{\"turnId\":\"trn_00000000000000000000000000000007\",\"seq\":31,\"startedUtc\":\"2026-12-10T21:00:00+00:00\",\"outcome\":\"endTurn\",\"durationMs\":2500,\"goalTurn\":2,"
            + "\"prompt\":\"list it\",\"promptCut\":false,\"answers\":[{\"request\":1,\"text\":\"Listing.\",\"textCut\":false,\"reasoning\":\"\",\"reasoningCut\":false,\"stop\":\"toolUse\",\"inputTokens\":900,\"outputTokens\":40,\"durationMs\":1200,"
            + "\"calls\":[{\"callId\":\"c1\",\"tool\":\"ls\",\"summary\":\".\",\"arguments\":\"{}\",\"outcome\":\"failed\",\"detail\":\"not found (AG1-TLS-004)\",\"errorCode\":\"AG1-TLS-004\",\"fullRights\":true,\"durationMs\":12,"
            + "\"result\":{\"length\":5,\"text\":\"{\\u0022a\\u0022}\"}}]}]}],\"earlierBefore\":31}",
            read);
    }

    [Fact]
    public void A_long_result_is_given_as_its_head_and_tail_with_the_count_cut_between_them()
    {
        string text = new string('a', 2_000) + new string('b', 2_000);

        JsonDocuments.Result bounded = JsonMapping.Result(text.Length, text, whole: true);
        JsonDocuments.Result started = JsonMapping.Result(9_000, text, whole: false);

        Assert.Null(bounded.Text);
        Assert.Equal((CallResults.Head, CallResults.Tail, 1_000), (bounded.Head!.Length, bounded.Tail!.Length, bounded.CutCharacters));
        Assert.Equal((CallResults.Head, (string?)null, 9_000 - CallResults.Head), (started.Head!.Length, started.Tail, started.CutCharacters));
        Assert.Equal(
            "{\"version\":1,\"sessionId\":\"s\",\"turnId\":\"t\",\"request\":1,\"callId\":\"c1\",\"tool\":\"read\",\"outcome\":\"done\",\"length\":3,\"text\":\"abc\",\"whole\":true}",
            JsonSerializer.Serialize(new JsonDocuments.CallResult(CliJson.Version, "s", "t", 1, "c1", "read", "done", null, 3, "abc", true), CliJsonContext.Default.CallResult));
    }

    [Fact]
    public void A_timeline_usage_and_context_explanation_are_written_under_these_names()
    {
        var entry = new TimelineEntryBody(4, At, 1_000, TimelineKinds.Retry, "request 1/1 failed") { TurnId = "trn_x", Turn = 1, Request = 1, Attempt = 2, DelayMs = 750, ErrorClass = "transient", Code = "AG1-PRV-017" };
        var totals = new TimelineTotalsBody(
            1, new Dictionary<string, int>(StringComparer.Ordinal) { ["endTurn"] = 1 }, 1, 2_150, 2_000, 50, 300, 120, 4_200, 1,
            new Dictionary<string, int>(StringComparer.Ordinal) { ["AG1-PRV-017"] = 1 }, 0, new Dictionary<string, int>(StringComparer.Ordinal), 0, 0, 0, 0,
            new Dictionary<string, int>(StringComparer.Ordinal), 0, new Dictionary<string, int>(StringComparer.Ordinal));
        var total = new UsageTotalBody(1, 100, 2_000, 50, 300, 120, [new UsageCostBody("USD", "0.007050", 7_050_000_000)], 0, 0, false);
        var usage = new UsageBody(
            "2026-12-10", "2026-12-10", total, [new UsageSessionBody(new SessionId(5), total, total, [])], [new UsageDayBody("2026-12-10", total)],
            [new UsageModelBody("anthropic", "claude", total)], new UsageLimitsBody("USD", new UsageCostBody("USD", "0", 0), 0, Session: "5"));
        var explain = new JsonDocuments.ContextExplain(
            CliJson.Version, "ses_5", [new JsonDocuments.CompiledRequest(1, "trn_x", 1, new JsonDocuments.CompileFigures(9, 8, 7, 6, 5, 4, 3, 2, 1, 0, 3, true, new JsonDocuments.Rungs(1, 0, 0, 0, 0, 0, 0)), "pressure", null)],
            [new JsonDocuments.Compaction("cpt_1", 1, 10, 11, "art_1")], null, [new JsonDocuments.LedgerEntry(4, "resultStub", null, "art_2")]);

        string timeline = JsonSerializer.Serialize(new JsonDocuments.Timeline(CliJson.Version, "ses_5", At, At, [entry], totals), CliJsonContext.Default.Timeline);
        string used = JsonSerializer.Serialize(JsonMapping.Usage(usage), CliJsonContext.Default.Usage);
        string explained = JsonSerializer.Serialize(explain, CliJsonContext.Default.ContextExplain);

        Assert.Equal(
            "{\"version\":1,\"sessionId\":\"ses_5\",\"firstUtc\":\"2026-12-10T21:00:00+00:00\",\"lastUtc\":\"2026-12-10T21:00:00+00:00\",\"entries\":[{\"seq\":4,\"atUtc\":\"2026-12-10T21:00:00+00:00\",\"offsetMs\":1000,"
            + "\"kind\":\"request.retried\",\"text\":\"request 1/1 failed\",\"turnId\":\"trn_x\",\"turn\":1,\"request\":1,\"attempt\":2,\"delayMs\":750,\"errorClass\":\"transient\",\"code\":\"AG1-PRV-017\"}],"
            + "\"totals\":{\"turns\":1,\"turnOutcomes\":{\"endTurn\":1},\"requests\":1,\"inputTokens\":2150,\"cachedTokens\":2000,\"cacheWriteTokens\":50,\"outputTokens\":300,\"reasoningTokens\":120,\"requestMs\":4200,"
            + "\"retries\":1,\"retryCodes\":{\"AG1-PRV-017\":1},\"rebases\":0,\"rebaseReasons\":{},\"cacheLostTokens\":0,\"compactions\":0,\"compactionsAbandoned\":0,\"guardBlocks\":0,\"guardTools\":{},\"goalStalls\":0,\"stallReasons\":{}}}",
            timeline);
        const string Total = "{\"requests\":1,\"freshInput\":100,\"cacheRead\":2000,\"cacheWrite\":50,\"output\":300,\"reasoning\":120,\"costs\":[{\"currency\":\"USD\",\"amount\":\"0.007050\",\"picos\":7050000000}],\"unpriced\":0,\"free\":0,\"atMost\":false}";
        Assert.Equal(
            "{\"version\":1,\"since\":\"2026-12-10\",\"until\":\"2026-12-10\",\"total\":" + Total + ",\"sessions\":[{\"sessionId\":\"ses_00000000000000000000000000000005\",\"total\":" + Total + ",\"own\":" + Total + ",\"subagents\":[]}],"
            + "\"days\":[{\"day\":\"2026-12-10\",\"total\":" + Total + "}],\"models\":[{\"provider\":\"anthropic\",\"model\":\"claude\",\"total\":" + Total + "}],"
            + "\"limits\":{\"currency\":\"USD\",\"session\":\"5\",\"spentToday\":{\"currency\":\"USD\",\"amount\":\"0\",\"picos\":0},\"unpricedToday\":0}}",
            used);
        Assert.Equal(
            "{\"version\":1,\"sessionId\":\"ses_5\",\"requests\":[{\"number\":1,\"turnId\":\"trn_x\",\"request\":1,\"report\":{\"tokensBefore\":9,\"tokensAfter\":8,\"target\":7,\"lowWater\":6,\"fixedTokens\":5,\"protectedMessages\":4,"
            + "\"leasedTokens\":3,\"residentStubTokens\":2,\"headroom\":1,\"overTargetTokens\":0,\"unchangedPrefix\":3,\"rebase\":true,\"atRung\":{\"resultStub\":1,\"payloadStub\":0,\"thinkingDropped\":0,\"metadataEvicted\":0,"
            + "\"roundPruned\":0,\"segmentArchived\":0,\"summarised\":0}},\"rebaseReason\":\"pressure\"}],\"compactions\":[{\"compactionId\":\"cpt_1\",\"afterRequest\":1,\"cutSeq\":10,\"keptFromSeq\":11,\"summaryRef\":\"art_1\"}],"
            + "\"ledger\":[{\"messageSeq\":4,\"rung\":\"resultStub\",\"artifactId\":\"art_2\"}]}",
            explained);
    }

    [Fact]
    public async Task Each_command_prints_one_json_document_on_one_line_and_nothing_else()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "alpha\nbeta\n", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionId session = (await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")), ModelScript.Say("Read.")))).SessionId;
        await owner.PromptAsync(session, "read the notes");
        string id = session.ToString();

        string[][] commands =
        [
            ["session", "list", "--json"],
            ["session", "read", id, "--results", "--json"],
            ["session", "read", id, "--result", "c1", "--json"],
            ["session", "timeline", id, "--json"],
            ["usage", "--json"],
            ["context", "explain", "--session", id, "--json"],
            ["context", "explain", "--session", id, "--request", "1", "--json"],
        ];
        var documents = new List<JsonElement>();
        foreach (string[] command in commands)
        {
            var terminal = ScriptedTerminal.ApprovingHostControl();
            int exit = await RunTests.AgAsync(bench, terminal, offline: true, command);

            Assert.True(exit == ExitCodes.Success, string.Join(' ', command) + ": " + string.Join('\n', terminal.Errors));
            Assert.Empty(terminal.Errors);
            Assert.EndsWith("\n", terminal.Output, StringComparison.Ordinal);
            Assert.DoesNotContain('\n', terminal.Output[..^1]);
            Assert.All(terminal.Output, static c => Assert.True(c < 128, "the JSON is ASCII"));
            using JsonDocument parsed = JsonDocument.Parse(terminal.Output);
            Assert.Equal(1, parsed.RootElement.GetProperty("version").GetInt32());
            documents.Add(parsed.RootElement.Clone());
        }

        Assert.Equal(id, documents[0].GetProperty("sessions")[0].GetProperty("sessionId").GetString());
        JsonElement call = documents[1].GetProperty("turns")[0].GetProperty("answers")[0].GetProperty("calls")[0];
        Assert.Equal(("c1", "read", "done"), (call.GetProperty("callId").GetString(), call.GetProperty("tool").GetString(), call.GetProperty("outcome").GetString()));
        Assert.Contains("alpha", call.GetProperty("result").GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.True(documents[2].GetProperty("whole").GetBoolean());
        Assert.Contains("alpha", documents[2].GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal(2, documents[3].GetProperty("totals").GetProperty("requests").GetInt32());
        Assert.Equal(JsonValueKind.Object, documents[4].GetProperty("total").ValueKind);
        Assert.Equal(2, documents[5].GetProperty("requests").GetArrayLength());
        Assert.Equal(1, documents[6].GetProperty("requests").GetArrayLength());
        Assert.Equal(JsonValueKind.Array, documents[6].GetProperty("made").ValueKind);
    }
}
