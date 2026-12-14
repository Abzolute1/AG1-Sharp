using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Reviewing.ReviewGreet;
using static Ag1.Kernel.Tests.Support.ReviewBench;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// The prompt-cache finding of 2026-12-11: a server that caches by prefix re-read some 1,700 to 3,700 tokens of every AG1 request, because
/// each request dropped the harness state the one before it had ended with. Now every state stands where it was sent, each after the first
/// of a turn as what changed, and between two rewrite points each request is the one before it with only new messages after it: for a
/// long goal, a subagent's conversation and the review's own session.
/// </summary>
public sealed class PromptPrefixTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Over_a_long_goal_each_request_between_rewrite_points_extends_the_one_before()
    {
        PrefixBench.Run run = await PrefixBench.RunAsync(requests: 120, Ct);

        // The table, with how far back each section stands as the wire writes the states, and as it would without the bound.
        string table = run.Table() + run.ReachTable(TailText.LocalWholeAfter) + run.ReachTable(null);
        TestContext.Current.TestOutputHelper?.WriteLine(table);
        if (Environment.GetEnvironmentVariable("AG1_PREFIX_BENCH_OUT") is { Length: > 0 } path)
        {
            await File.WriteAllTextAsync(path, table, Ct);
        }

        Assert.Equal(120, run.Requests.Count);
        IReadOnlyList<PrefixBench.Row> rows = run.Rows();

        // The bench is what it claims: two turns cut at the request limit, the history rewritten more than once, a state in every request.
        Assert.True(run.Outcomes.Count(static outcome => outcome == TurnOutcome.RequestLimit) >= 2, table);
        Assert.True(rows.Count(static row => row.Rebase is not null) >= 2, table);
        Assert.All(run.Requests, static sent => Assert.IsType<TailMessage>(sent.Request.Messages[^1]));

        // Between rewrite points nothing a request sent changes: the next one starts with all of it.
        string[] broken = [.. rows.Where(static row => row.Rebase is null && row.Common != row.Earlier).Select(static row => $"request {row.Index} keeps {row.Common} of {row.Earlier}")];
        Assert.True(broken.Length == 0, string.Join("\n", broken) + "\n" + table);

        // The states that stay in view cost little, and the history stays within the window it is planned for.
        Assert.True(rows.Where(static row => row.Rebase is null && row.Number != 1).Average(static row => row.LiveTail) < 600, table);
        Assert.All(rows, row => Assert.True(row.Later < PrefixBench.Profile.ContextWindow, table));

        // No section of the state stands further back from the end of a prompt than the bound and the state after it (review of
        // 2026-12-11); the bound was at work, writing states whole again within turns, and the requests above still extend each other.
        foreach (PrefixBench.Sent sent in run.Requests)
        {
            string newest = ((TailMessage)TailText.InPlace(sent.Request.Messages, TailText.LocalWholeAfter)[^1]).Text;
            long most = PrefixBench.Tokens(TailText.LocalWholeAfter + newest.Length);
            Assert.All(PrefixBench.Reach(sent.Request, TailText.LocalWholeAfter), reach => Assert.True(reach.Value <= most, $"{reach.Key} stands {reach.Value} back in request {sent.Turn}/{sent.Number}\n{table}"));
        }

        int again = run.Requests.Count(static sent => !string.Equals(
            ((TailMessage)TailText.InPlace(sent.Request.Messages, TailText.LocalWholeAfter)[^1]).Text,
            ((TailMessage)TailText.InPlace(sent.Request.Messages)[^1]).Text,
            StringComparison.Ordinal));
        Assert.True(again >= 3, $"the state was written whole again in {again} requests\n{table}");
    }

    /// <summary>
    /// The sweep behind <c>ProviderProfile.KeepsStatesFromWindow</c>, run by hand: with <c>AG1_PREFIX_SWEEP</c> naming the wire of the build
    /// (for example <c>keep</c> or <c>live</c>), the bench's goal at windows of 16k, 32k, 64k and 131k, one line each, appended to the file
    /// <c>AG1_PREFIX_BENCH_OUT</c> names.
    /// </summary>
    [Fact]
    public async Task Sweep_over_windows_when_asked()
    {
        if (Environment.GetEnvironmentVariable("AG1_PREFIX_SWEEP") is not { Length: > 0 } wire || Environment.GetEnvironmentVariable("AG1_PREFIX_BENCH_OUT") is not { Length: > 0 } path)
        {
            Assert.Skip("Set AG1_PREFIX_SWEEP and AG1_PREFIX_BENCH_OUT to run the sweep.");
            return;
        }

        // AG1_PREFIX_WINDOWS narrows the sweep to the windows it lists (comma-separated); AG1_PREFIX_WORKING fixes the working ceiling in
        // tokens instead of Auto (the real runs of 2026-12-11 worked at Auto's prior of 48,000 on a 131,072 window).
        int[] windows = Environment.GetEnvironmentVariable("AG1_PREFIX_WINDOWS") is { Length: > 0 } listed
            ? [.. listed.Split(',').Select(static one => int.Parse(one, System.Globalization.CultureInfo.InvariantCulture))]
            : [16_384, 32_768, 65_536, 131_072];
        int? working = Environment.GetEnvironmentVariable("AG1_PREFIX_WORKING") is { Length: > 0 } ceiling ? int.Parse(ceiling, System.Globalization.CultureInfo.InvariantCulture) : null;
        foreach (int window in windows)
        {
            PrefixBench.Run run = await PrefixBench.RunAsync(requests: 120, Ct, window, working);
            await File.AppendAllTextAsync(path, run.SweepLine(wire) + Environment.NewLine + (run.Requests.Count > 1 ? run.Breakdown(wire) : string.Empty), Ct);        }
    }

    [Fact]
    public void The_counts_keep_the_states_by_the_same_window_rule_as_the_wire()
    {
        foreach (int window in new[] { 32_768, ProviderProfile.KeepsStatesFromWindow - 1, ProviderProfile.KeepsStatesFromWindow, 131_072 })
        {
            ProviderProfile profile = ProviderProfile.LocalDefault with { ContextWindow = window, MaxOutputTokens = 8_192 };
            Ag1.Kernel.Context.Compiler.WireCounter counter = Ag1.Kernel.Context.Compiler.WireCounter.For(profile);
            Assert.Equal(Ag1.Providers.OpenAi.OpenAiRequest.KeepsStates(profile), counter.SendsRecordedTails);
            Assert.Equal(counter.SendsRecordedTails ? TailText.LocalWholeAfter : null, counter.WholeTailAfter);
            Assert.Equal(window >= ProviderProfile.KeepsStatesFromWindow, counter.SendsRecordedTails);
        }
    }

    [Fact]
    public async Task A_subagents_requests_each_extend_the_one_before()
    {
        const int Reads = 8;
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>
        {
            _ => ModelScript.Call(("task1", "task", """{"profile":"explore","prompt":"Read every note and say what they agree on."}""")),
        };
        steps.AddRange(Enumerable.Range(1, Reads).Select(note => (Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>)(_ => ModelScript.Call(($"read{note}", "read", $$"""{"path":"notes/{{note}}.md"}""")))));
        steps.Add(_ => ModelScript.Say("They agree on the release date."));
        steps.Add(_ => ModelScript.Say("Done."));
        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.ShowEveryTool();
        for (int note = 1; note <= Reads; note++)
        {
            bench.Tools.Files[$"notes/{note}.md"] = string.Concat(Enumerable.Range(1, 60).Select(line => $"note {note} line {line}: the release is on the first of the month\n"));
        }

        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Ask a subagent to read the notes.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<SubagentSpawned>());
        IReadOnlyList<ModelRequest> child = [.. model.Requests.Skip(1).Take(Reads + 1)];
        Assert.All(child, static request => Assert.Contains(request.Messages.OfType<UserMessage>(), static message => message.Text.Contains("Read every note", StringComparison.Ordinal)));
        Assert.Empty(PrefixBench.NotExtending(child));
        Assert.Empty(PrefixBench.NotExtending([model.Requests[0], model.Requests[^1]]));
    }

    [Fact]
    public async Task The_reviews_requests_each_extend_the_one_before()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => RunGreet(),
            _ => RunShout(),
            _ => CheckBench.Call("read", """{"path":"lib/greet.js"}"""),
            _ => Verdict([], [.. EnoughChecked, ShoutChecked]),
            _ => ModelScript.Say("Reviewed."));
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Module, "Hello, Ada!\n", "HELLO, ADA!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        Assert.Equal(6, model.Requests.Count);
        Assert.Empty(PrefixBench.NotExtending([.. model.Requests.Skip(1).Take(4)]));
        Assert.Empty(PrefixBench.NotExtending([model.Requests[0], model.Requests[5]]));
    }
}
