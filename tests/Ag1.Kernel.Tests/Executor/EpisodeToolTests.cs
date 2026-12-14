using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The <c>episode</c> tool (design spec P4.4 contract 5, AC-4.05; plan revision 38, S4): one open episode; a close
/// names its outcome, its claims and its own range of the journal; completed needs a receipt that passed, also with an
/// empty task state; search ranks the workspace's closed episodes with their files' health; and the best matches for
/// the user's message stand in the tail of every request of the turn.
/// </summary>
public sealed class EpisodeToolTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string CacheSha => ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("class Cache;"));

    [Fact]
    public async Task An_episode_opens_closes_over_its_own_events_and_is_found_by_search_with_its_files_health()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("e0", "episode", """{"op":"close","outcome":"failed"}""")),
            ModelScript.Call(("e1", "episode", """{"op":"open","title":"Fix the flaky cache test"}""")),
            ModelScript.Call(("e2", "episode", """{"op":"open","title":"A second one"}""")),
            ModelScript.Call(("e3", "episode", """{"op":"close","outcome":"completed","claims":[{"kind":"result","statement":"Done.","sources":["verify:vrf_0000000000000000000000000000beef"]}]}""")),
            ModelScript.Call(("s0", "episode", """{"op":"search","query":"flaky cache test"}""")),
            ModelScript.Call(("e4", "episode", $$"""{"op":"close","outcome":"failed","claims":[{"kind":"failure","statement":"The cache test fails under load.","sources":["file:src/cache.cs@sha256:{{CacheSha}}"]}]}""")),
            ModelScript.Call(("e6", "episode", """{"op":"close","outcome":"failed"}""")),
            ModelScript.Call(("e5", "episode", """{"op":"search","query":"flaky cache test"}""")),
            ModelScript.Say("Searched."));
        bench.ShowEveryTool();
        Healthy(bench);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work on it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        EpisodeOpened opened = Assert.Single(events.OfType<EpisodeOpened>());
        EpisodeClosed closed = Assert.Single(events.OfType<EpisodeClosed>());
        Assert.Equal((opened.EpisodeId, EpisodeOutcome.Failed, 1), (closed.EpisodeId, closed.Outcome, closed.Claims.Count));
        // Its range is its own events: from its episode.opened to the event just before its episode.closed.
        IReadOnlyList<JournalEvent> stored = await bench.Reader.ReadStreamAsync(StreamId.ForSession(session.SessionId), default, 1_000, Ct);
        long openedAt = stored.Single(static e => string.Equals(e.Type, "episode.opened", StringComparison.Ordinal)).Seq.Value;
        long closedAt = stored.Single(static e => string.Equals(e.Type, "episode.closed", StringComparison.Ordinal)).Seq.Value;
        Assert.Equal((openedAt, closedAt - 1), (closed.FirstSeq, closed.LastSeq));

        // While it was open it was not found: only closed episodes are.
        Assert.Equal(0, ResultOf(bench.Model.Requests[5]).RootElement.GetProperty("episodes").GetArrayLength());

        // No open episode to close; a second open; a close citing a receipt that does not exist; a second close.
        Assert.Equal(
            [ErrorCodes.ToolArgumentsInvalid.Value, ErrorCodes.PreconditionViolated.Value, ErrorCodes.PayloadInvalid.Value, ErrorCodes.ToolArgumentsInvalid.Value],
            events.OfType<OpFailed>().Select(static failed => failed.ErrorCode),
            StringComparer.Ordinal);

        // Found with its score: phrase 40 + flaky 7 + cache 14 + test 12 (worked out in EpisodeScoreTests) + health 3.
        using JsonDocument found = Result(bench.Model.Requests[^1]);
        JsonElement first = found.RootElement.GetProperty("episodes")[0];
        Assert.Equal((opened.EpisodeId.ToString(), "failed", 76), (first.GetProperty("id").GetString(), first.GetProperty("outcome").GetString(), first.GetProperty("score").GetInt32()));
        Assert.Single(events.OfType<OpProposed>(), static proposed => string.Equals(proposed.Kind, KernelTools.HealthKind, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_completed_close_that_cites_no_check_is_refused_with_what_to_do_even_with_no_task_state()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("e1", "episode", """{"op":"open","title":"Try it"}""")),
            ModelScript.Call(("e2", "episode", """{"op":"close","outcome":"completed"}""")),
            ModelScript.Say("Refused."));
        bench.ShowEveryTool();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("try", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<EpisodeClosed>());
        // Refused by the tool, as wrong arguments with the way out, before the journal would refuse it as a broken precondition (2026-12-04).
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Assert.Contains("close it as partial", bench.Model.Requests[2].ToolResults()[^1].Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_best_matches_for_the_users_message_stand_in_the_tail_of_every_request_of_its_turn()
    {
        var workspace = WorkspaceId.New(new Testing.SequentialIdSource(7_000));
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("e1", "episode", """{"op":"open","title":"Fix the flaky cache test"}""")),
            ModelScript.Call(("e2", "episode", $$"""{"op":"close","outcome":"failed","claims":[{"kind":"failure","statement":"The cache test fails\nunder load.","sources":["file:src/cache.cs@sha256:{{CacheSha}}"]}]}""")),
            ModelScript.Say("Closed."),
            ModelScript.Call(("r1", "read", """{"path":"src/cache.cs"}""")),
            ModelScript.Say("Again."),
            ModelScript.Say("Unrelated."),
            ModelScript.Say("Elsewhere."));
        bench.ShowEveryTool();
        Healthy(bench);
        SessionActor first = await bench.StartSessionAsync(workspace);
        await first.PromptAsync("work on it", Ct);
        EpisodeId episode = Assert.Single((await bench.EventsAsync(first.SessionId)).OfType<EpisodeClosed>()).EpisodeId;

        // A later session of the workspace: the message scores 28 + 15 + 2 + 3 = 48 for the episode, and it is shown.
        SessionActor later = await bench.StartSessionAsync(workspace);
        await later.PromptAsync("the flaky cache test again", Ct);
        string pointer = $"<episodes>\n{episode} [failed] Fix the flaky cache test: The cache test fails under load.\n</episodes>";
        Assert.Contains(pointer, Tail(bench.Model.Requests[^2]), StringComparison.Ordinal);
        Assert.Contains(pointer, Tail(bench.Model.Requests[^1]), StringComparison.Ordinal);

        // "cache" alone scores 14 + 3 = 17, under 20: not shown.
        await later.PromptAsync("cache", Ct);
        Assert.DoesNotContain("<episodes>", Tail(bench.Model.Requests[^1]), StringComparison.Ordinal);

        // A session of another workspace never sees it.
        SessionActor elsewhere = await bench.StartSessionAsync();
        await elsewhere.PromptAsync("the flaky cache test again", Ct);
        Assert.DoesNotContain("<episodes>", Tail(bench.Model.Requests[^1]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_search_returns_five_by_default_with_three_claims_each_and_three_pointers_stand_in_the_tail()
    {
        string claims = string.Join(",", Enumerable.Range(1, 4).Select(static n => $$"""{"kind":"decision","statement":"The cache, claim {{n}}."}"""));
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call([.. Enumerable.Range(1, 7).SelectMany(n => new[]
            {
                (string.Create(CultureInfo.InvariantCulture, $"o{n}"), "episode", $$"""{"op":"open","title":"Episode {{n}} about the cache"}"""),
                (string.Create(CultureInfo.InvariantCulture, $"c{n}"), "episode", $$"""{"op":"close","outcome":"partial","claims":[{{claims}}]}"""),
            })]),
            ModelScript.Call(("s1", "episode", """{"op":"search","query":"the cache"}"""), ("s2", "episode", """{"op":"search","query":"the cache","limit":7}""")),
            ModelScript.Call(("x1", "episode", """{"op":"open","title":"Stale"}"""), ("x2", "episode", """{"op":"close","outcome":"failed","claims":[{"kind":"failure","statement":"x","sources":["file:src/cache.cs@sha256:0000000000000000000000000000000000000000000000000000000000000000"]}]}""")),
            ModelScript.Say("Searched."),
            ModelScript.Say("Again."));
        bench.ShowEveryTool();
        Healthy(bench);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work", Ct);

        string[] results = [.. bench.Model.Requests[2].Messages.OfType<ToolResultMessage>().TakeLast(2).Select(static result => result.Content)];
        using JsonDocument usual = JsonDocument.Parse(results[0][results[0].IndexOf('{', StringComparison.Ordinal)..(results[0].LastIndexOf('}') + 1)]);
        using JsonDocument seven = JsonDocument.Parse(results[1][results[1].IndexOf('{', StringComparison.Ordinal)..(results[1].LastIndexOf('}') + 1)]);
        Assert.Equal(5, usual.RootElement.GetProperty("episodes").GetArrayLength());
        Assert.Equal(7, seven.RootElement.GetProperty("episodes").GetArrayLength());
        Assert.All(usual.RootElement.GetProperty("episodes").EnumerateArray(), static episode => Assert.Equal(3, episode.GetProperty("claims").GetArrayLength()));

        // A file cited as it is not is refused; the stale episode stays open.
        Assert.Equal(ErrorCodes.ReferenceUnresolved.Value, Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<OpFailed>()).ErrorCode);

        // "the cache" scores far above 20 for all seven; three stand in the tail.
        await session.PromptAsync("the cache", Ct);
        string tail = Tail(bench.Model.Requests[^1]);
        string section = tail[(tail.IndexOf("<episodes>\n", StringComparison.Ordinal) + "<episodes>\n".Length)..tail.IndexOf("\n</episodes>", StringComparison.Ordinal)];
        Assert.Equal(3, section.Split('\n').Length);
    }

    private static void Healthy(KernelBench bench)
    {
        bench.Tools.Files["src/cache.cs"] = "class Cache;";
        bench.Tools.On("digest", call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, Digests(bench, call.Arguments))));
    }

    private static string Tail(ModelRequest request) => request.Messages.OfType<TailMessage>().Last().Text;

    private static JsonDocument ResultOf(ModelRequest request) => Result(request);

    private static JsonDocument Result(ModelRequest request)
    {
        string content = request.Messages.OfType<ToolResultMessage>().Last().Content;
        return JsonDocument.Parse(content[content.IndexOf('{', StringComparison.Ordinal)..(content.LastIndexOf('}') + 1)]);
    }

    private static string Digests(KernelBench bench, JsonElement arguments)
    {
        var files = arguments.GetProperty("paths").EnumerateArray().Select(path => path.GetString()!).Select(path =>
            bench.Tools.Files.TryGetValue(path, out string? content)
                ? $$"""{"path":"{{path}}","sha256":"{{ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(content))}}"}"""
                : $$"""{"path":"{{path}}","sha256":null}""");
        return "{\"files\":[" + string.Join(",", files) + "]}";
    }
}
