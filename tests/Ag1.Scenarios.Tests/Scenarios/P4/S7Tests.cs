using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Scenarios.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Scenarios.Tests.Scenarios.P4;

/// <summary>
/// Scenario S7 (design spec P4.7, AC-4.21; plan revisions 53 and 54): context pressure, 120 tool rounds with large
/// outputs in the scenarios' window; and, the same with 150 rounds, §11's EX-A4 (plan revision 131, H10), whose every request
/// also has each tool call matched by its result. The goal ends <c>Completed</c>. The ladder rebases at least five times and never
/// summarises; the task state, the todo and the lease are in every request's tail; every original output stays
/// recoverable; and between consecutive requests that are not rebases at least 90 % of the history stands unchanged.
/// </summary>
public sealed class S7Tests
{
    private const string Statement = "Calc.Add subtracts; the tests say it should add.";
    private const string Todo = "Run every build step, then fix Calc.Add.";

    /// <summary>
    /// What P4 adds to every request of S7 beyond the head, measured on 2026-11-19 (plan revision 54, V3b): the tail
    /// (the goal, the focus, the task state, the todo, the lease), 278 tokens.
    /// </summary>
    private const int TailTokens = 300;

    /// <summary>
    /// What R1 to R6 can never take out of a request of S7 under pressure, measured on 2026-11-19 at 2,604 to 2,622
    /// tokens: the last user message, the last three answers with their results and the leased result, each round
    /// about 452 tokens at the smallest output that can be reduced; the rounds of the Kernel tools, whose small results
    /// have no artifact and are never archived; and the markers.
    /// </summary>
    private const int FloorTokens = 2_700;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(120, false)]
    [InlineData(150, true)]
    public async Task Large_rounds_complete_with_rebases_and_without_a_summary(int rounds, bool writesProgress)
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>
        {
            _ => Call("task_state", "{\"op\":\"add\",\"kind\":\"hypothesis\",\"statement\":\"" + Statement + "\",\"confidence\":\"medium\"}"),
            _ => Call("todo", "{\"op\":\"add\",\"text\":\"" + Todo + "\"}"),
            _ => Call("shell", Command(0)),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => Call("artifact", "{\"op\":\"lease\",\"id\":\"" + Leasable(requests[^1]) + "\",\"minutes\":1440}"),
        };
        for (int round = 1; round < rounds; round++)
        {
            // Over 150 rounds a goal must show progress, or three 50-request turns of commands alone stall it (contract 12):
            // a note written every 50 rounds changes the sources, as a long goal's work does.
            if (writesProgress && round % 50 == 0)
            {
                string note = "{\"path\":\"notes/progress-" + round.ToString(CultureInfo.InvariantCulture) + ".md\",\"content\":\"after round " + round.ToString(CultureInfo.InvariantCulture) + "\",\"expectedSha256\":\"absent\"}";
                steps.Add(_ => Call("write", note));
            }

            string command = Command(round);
            steps.Add(_ => Call("shell", command));
        }

        steps.Add(_ => Call("write", Fix.Calc));
        steps.Add(_ => Check("build"));
        steps.Add(_ => Check("test"));
        steps.Add(requests => Complete(Receipts(requests)));
        steps.Add(_ => ModelScript.Say("Done."));
        var model = new CompactingModel((_, _) => ModelScript.Say("No summary."), [.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { Context = Window };
        bench.ModelOverride = model;
        bench.Tools.Environment = new([Domain.Containment.ContainmentTier.ReadOnly, Domain.Containment.ContainmentTier.Write], [new ScriptedToolHost().Environment.Interpreters[0], Pin("dotnet.exe")]);
        await bench.SetModeAsync(Domain.Policy.SessionMode.Autonomous);
        FixtureWorkspace.Load(bench.Tools);

        // Each round's command writes a large log of its own, above the size from which a result can be reduced.
        bench.Tools.On("shell", static call => ScriptedToolHost.RunAsync(call, Output(Round(call.Text("command")!)), exitCode: 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Run every build step, then make Calc.Add add so that the tests pass", [], GoalMode.Direct), Ct);

        // A turn makes at most 50 requests; the goal goes on in the next turn, as a user would let it.
        for (int turn = 0; turn < 5 && !(await bench.EventsAsync(session.SessionId)).OfType<GoalCompleted>().Any(); turn++)
        {
            await session.PromptAsync("Continue the goal.", Ct);
        }

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<GoalCompleted>());
        Assert.Empty(events.OfType<CompactionActivated>());
        Assert.Empty(model.Summaries);
        Assert.All(events.OfType<ContextCompiled>(), static compiled => Assert.Equal(0, compiled.Compile!.AtRung.Summarised));

        // The ladder alone keeps every request within its target: F + history <= T (EX-A4).
        Assert.All(events.OfType<ContextCompiled>(), AssertOverTargetReported);
        Assert.True(events.OfType<ContextRebased>().Count(static rebased => rebased.Reason == RebaseReason.Pressure) >= 5, events.OfType<ContextRebased>().Count().ToString(CultureInfo.InvariantCulture) + " rebases");
        Assert.Equal(rounds, bench.Tools.ToolCalls.Count(static call => call.Tool is "shell"));

        AssertToolPairsMatched(model.Requests);

        // The task state, the todo and the lease are in every tail from the request after the lease on.
        string lease = Domain.Ids.TypedId.Format(Assert.Single(events.OfType<LeaseGranted>()).ArtifactId);
        int leased = model.Requests.ToList().FindIndex(request => Tail(request).Contains(lease, StringComparison.Ordinal));
        Assert.InRange(leased, 5, 6);
        Assert.All(model.Requests.Skip(leased), request =>
        {
            string tail = Tail(request);
            Assert.Contains(Statement, tail, StringComparison.Ordinal);
            Assert.Contains(Todo, tail, StringComparison.Ordinal);
            Assert.Contains(lease, tail, StringComparison.Ordinal);
        });

        await AssertOriginalsRecoverableAsync(bench, events, rounds);
        AssertPrefixesStable(model.Requests, [.. events.OfType<ContextCompiled>()], rounds);
    }

    /// <summary>No unmatched tool pair in any request: each call answered by its result, each result answering a call (EX-A4).</summary>
    /// <summary>
    /// Within a turn the view only grows until the guard rewrites it (context pass 2B): a request may stand over its target, and what is
    /// over is reported exactly; none goes past the room the window leaves.
    /// </summary>
    private static void AssertOverTargetReported(ContextCompiled compiled)
    {
        CompileReport report = compiled.Compile!;
        long inView = report.FixedTokens + report.TokensAfter + (report.Correction ?? 0);

        // Over the target is what the target measures: the request less the harness states a server on the owner's machine keeps in place
        // (2026-12-11); the window below counts them in full.
        Assert.Equal(compiled.Stats.EstimatedTokens, inView);
        Assert.Equal(Math.Max(0, inView - Kernel.Context.Working.RewriteScheduler.OffTarget(compiled) - report.Target), report.OverTargetTokens);
        Assert.True(inView <= report.View!.Window - report.View.Reserved, compiled.Request.ToString(CultureInfo.InvariantCulture) + ": " + inView.ToString(CultureInfo.InvariantCulture) + " tokens in view");
    }

    private static void AssertToolPairsMatched(IReadOnlyList<ModelRequest> requests) => Assert.All(requests, static request =>
    {
        string[] calls = [.. request.Messages.OfType<AssistantMessage>().SelectMany(static message => message.Blocks).OfType<ToolCallBlock>().Select(static call => call.Id).Order(StringComparer.Ordinal)];
        string[] answers = [.. request.Messages.OfType<ToolResultMessage>().Select(static result => result.ToolCallId).Order(StringComparer.Ordinal)];
        Assert.Equal(calls, answers, StringComparer.Ordinal);
    });

    /// <summary>Every round's output is stored, byte for byte, as the artifact of its call, whatever rung its message is at.</summary>
    private static async Task AssertOriginalsRecoverableAsync(KernelBench bench, IReadOnlyList<EventPayload> events, int rounds)
    {
        ArtifactRecorded[] results = [.. events.OfType<ArtifactRecorded>().Where(static artifact => artifact is { Kind: ArtifactKind.Result, Tool: "shell" })];
        Assert.Equal(rounds, results.Length);
        var seen = new HashSet<int>();
        foreach (ArtifactRecorded result in results)
        {
            await using Stream stored = await bench.Writer.Blobs.OpenReadAsync(result.Sha256, Ct);
            using var reader = new StreamReader(stored, Encoding.UTF8);
            string text = await reader.ReadToEndAsync(Ct);
            int round = int.Parse(Regex.Match(text, "build step (?<round>[0-9]+),", RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1)).Groups["round"].Value, CultureInfo.InvariantCulture);
            Assert.Contains(Output(round), Regex.Unescape(text), StringComparison.Ordinal);
            Assert.True(seen.Add(round));
        }
    }

    /// <summary>
    /// Between two consecutive requests of which the later is not a rebase, at least 90 % of the earlier one's history,
    /// counted in the bytes of its messages, is sent again unchanged at the start of the later one.
    /// </summary>
    private static void AssertPrefixesStable(IReadOnlyList<ModelRequest> requests, IReadOnlyList<ContextCompiled> compiled, int rounds)
    {
        Assert.Equal(requests.Count, compiled.Count);
        int compared = 0;
        for (int index = 1; index < requests.Count; index++)
        {
            if (compiled[index].Compile!.Rebase)
            {
                continue;
            }

            byte[][] before = [.. requests[index - 1].Messages.SkipLast(1).Select(ModelCodec.EncodeMessage)];
            byte[][] after = [.. requests[index].Messages.Select(ModelCodec.EncodeMessage)];
            long history = before.Sum(static message => (long)message.Length);
            long unchanged = before.Zip(after).TakeWhile(static pair => pair.First.AsSpan().SequenceEqual(pair.Second)).Sum(static pair => (long)pair.First.Length);
            Assert.True(unchanged * 10 >= history * 9, string.Create(CultureInfo.InvariantCulture, $"request {index + 1}: {unchanged} of {history} history bytes unchanged"));
            compared++;
        }

        Assert.True(compared >= rounds / 2, compared.ToString(CultureInfo.InvariantCulture) + " requests compared");
    }

    /// <summary>
    /// S7's window (plan revision 54, V3b): its low-water mark is the head, the tail and the floor, and above them the
    /// room for history that 8,000 tokens gave at the low-water mark; the target and the window follow by the default
    /// shares of 78 % and 62 %. A window too small fails the over-target assertion; one too large, the rebases.
    /// </summary>
    /// <remarks>
    /// A target is never below twice the head, since a profile whose head is more than half its target is refused (audit 2026-12-02,
    /// V4); the room above the low-water mark is then larger, and the rounds take longer to bring a request over the target.
    /// </remarks>
    private static Kernel.Context.Compiler.CompilerOptions Window => new(
        WindowTokens: (int)Math.Ceiling(Math.Max((ScenarioWindow.HeadTokens(null) + TailTokens + FloorTokens + ScenarioWindow.LowWaterRoom) / 0.78m, (2 * ScenarioWindow.HeadTokens(null)) + 1) / 0.62m));

    private static string Command(int round) => "{\"command\":\"dotnet build -p:Step=" + round.ToString(CultureInfo.InvariantCulture) + "\"}";

    private static int Round(string command) => int.Parse(command[(command.LastIndexOf('=') + 1)..], CultureInfo.InvariantCulture);

    private static string Output(int round)
    {
        string step = round.ToString(CultureInfo.InvariantCulture);
        return string.Concat(Enumerable.Range(1, 18).Select(line => "build step " + step + ", line " + line.ToString(CultureInfo.InvariantCulture) + ": the compiler wrote this line.\n"));
    }

    private static string Tail(ModelRequest request) => request.Messages[^1] switch
    {
        UserMessage user => user.Text,
        TailMessage tail => tail.Text,
        ToolResultMessage result => result.Content,
        _ => string.Empty,
    };

    private static string Leasable(ModelRequest request) =>
        Regex.Match(request.Messages.OfType<ToolResultMessage>().Last().Content, "\"id\":\"(?<id>art_[0-9a-f]{32})\",\"kind\":\"result\"", RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1)).Groups["id"].Value;
}
