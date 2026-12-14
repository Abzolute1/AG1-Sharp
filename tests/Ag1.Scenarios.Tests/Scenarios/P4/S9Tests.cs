using System.Globalization;
using System.Text.RegularExpressions;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Scenarios.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Scenarios.Tests.Scenarios.P4;

/// <summary>
/// Scenario S9 (design spec P4.7, AC-4.21; plan revisions 53 and 54): protected content alone exceeds the working
/// target, one enormous user message plus leased evidence. The goal's first turn reads many small logs, which no rung
/// before R7 can reduce, and leases the build log; the user then sends an enormous message. That message and the
/// leased log are protected and together exceed the target, so the reduction ladder cannot bring the request under it.
/// Changed by the audit of 2026-12-02, X7: this scenario asserted that rung R7 then runs once. R7 has its own trigger now,
/// <c>min(⌊0.84 × W⌋, W − output − margin)</c>, above the target: a request over its target that fits the window is sent as it is, with
/// what is over reported, and a summary, which loses detail, is the last resort, as in the reference. Here the request fits, so nothing is
/// summarised; the goal ends <c>Completed</c>, and the originals stay readable in the journal. (Summarising when a request does not fit
/// is the compaction tests' and the chunked summary tests' in the Kernel.)
/// </summary>
public sealed class S9Tests
{
    /// <summary>
    /// S9's working target (plan revision 54, V3c). In the scenarios' window (target about 10,000 tokens, a fixed cost
    /// of about 8,000) no history that fits before the message can be large enough for a summary to save C8's
    /// max(1,024 tokens, 20 % of the request) while contract 13 keeps the newest quarter of the window verbatim. With
    /// a target of 16,000 at the default 62 %, the first turn fits its target, the message and the lease alone exceed
    /// it, and the earlier logs are enough to summarise; the test asserts each of the three from the journal.
    /// </summary>
    // 16,000 until the system prompt gained its working-state section and the goal's tail its evidence lines (audit of
    // 2026-12-02, G8), some 650 estimated tokens of fixed cost; the target grew with them so that the premise holds as before.
    // 17,000 until a profile whose head is more than half its target was refused (audit 2026-12-02, V4): the target is now the head
    // and 12,000 tokens, which with the logs below keeps the three parts of the premise whatever the head weighs.
    private static int Target => ScenarioWindow.HeadTokens(null) + 12_000;

    // 24 until a server on the owner's machine was sent every harness state where it stood (the prompt-cache finding of 2026-12-11): each
    // state of the first turn stays in its history as what changed, and with 24 reads the first turn no longer fit its target. The logs
    // were many so that a summary would have enough to stand for; since X7 nothing here is summarised, and 12 or 16 keep the premise.
    private const int Logs = 16;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CompilerOptions Window => new(WindowTokens: (int)Math.Ceiling(Target / 0.62m));

    [Fact]
    public async Task Protected_content_over_the_target_that_fits_the_window_is_sent_unsummarised_and_the_goal_completes_with_its_originals_readable()
    {
        string enormous = "Here is the full build log of last night; keep it in mind while you fix Calc.Add:\n"
            + string.Concat(Enumerable.Range(1, 600).Select(static line => "warning CS0168: the variable 'e" + line.ToString(CultureInfo.InvariantCulture) + "' is declared but never used\n"));
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int log = 1; log <= Logs; log++)
        {
            string path = "{\"path\":\"logs/" + log.ToString(CultureInfo.InvariantCulture) + ".log\"}";
            steps.Add(_ => Call("read", path));
        }

        steps.AddRange(
        [
            _ => Call("read", """{"path":"logs/build.log"}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => Call("artifact", "{\"op\":\"lease\",\"id\":\"" + Leasable(requests[^1]) + "\"}"),
            _ => ModelScript.Say("Leased the build log; send what else you have."),
            _ => Call("write", Fix.Calc),
            _ => Check("build"),
            _ => Check("test"),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Done."),
        ]);
        var model = new CompactingModel(
            (request, _) => Call("submit_summary", "{\"objective\":\"Make Calc.Add add\",\"currentState\":\"Reading the files.\",\"nextSteps\":[],\"failedApproaches\":[],\"decisions\":[\"Read the earlier logs and leased the build log.\"],\"openItems\":[" + Ids(request) + "],\"fileRefs\":[\"src/Calc.cs\"],\"evidenceRefs\":[]}"),
            [.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { Context = Window };
        bench.ModelOverride = model;
        bench.Tools.Environment = Environment("dotnet.exe");
        await bench.SetModeAsync(Domain.Policy.SessionMode.Autonomous);
        FixtureWorkspace.Load(bench.Tools);
        for (int log = 1; log <= Logs; log++)
        {
            // Earlier logs, each below the size from which a result can be reduced: only a summary can stand for them.
            string step = log.ToString(CultureInfo.InvariantCulture);
            bench.Tools.Files["logs/" + step + ".log"] = string.Concat(Enumerable.Range(1, 19).Select(line => "info: step " + step + ", line " + line.ToString(CultureInfo.InvariantCulture) + ": the build went as planned.\n"));
        }

        bench.Tools.Files["logs/build.log"] = string.Concat(Enumerable.Repeat("error CS1002: ; expected at src/Calc.cs(5,42)\n", 30));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Make Calc.Add add, so that the tests pass", [], GoalMode.Direct), Ct);
        IReadOnlyList<EventPayload> first = await bench.EventsAsync(session.SessionId);
        Assert.Empty(first.OfType<CompactionActivated>());
        Assert.Single(first.OfType<LeaseGranted>());

        // The premise, first part: the first turn rewrote nothing it had sent before the message; within a turn the view only grows
        // (context pass 2B), so a request of it may stand over its target, reported exactly.
        Assert.Empty(first.OfType<ContextRebased>());
        Assert.All(first.OfType<ContextCompiled>(), static compiled => Assert.Equal(Math.Max(0, compiled.Compile!.FixedTokens + compiled.Compile.TokensAfter + (compiled.Compile.Correction ?? 0) - compiled.Compile.Target), compiled.Compile.OverTargetTokens));
        await session.PromptAsync(enormous, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<GoalCompleted>());
        Assert.Empty(events.OfType<CompactionReserved>());
        Assert.Single(events.OfType<LeaseGranted>());

        // The premise, second part: the message and the lease keep the requests over the target, and each is sent as it is, under the
        // trigger of R7 and within the window, with what is over reported.
        ContextCompiled[] later = [.. events.Skip(first.Count).OfType<ContextCompiled>()];
        Assert.NotEmpty(later);
        Assert.Contains(later, static compiled => compiled.Compile!.OverTargetTokens > 0);
        Assert.All(later, static compiled => Assert.Equal(0, compiled.Compile!.AtRung.Summarised));
        Assert.Equal(later.Length, events.OfType<TurnModelRequested>().Count(requested => later.Any(compiled => compiled.TurnId == requested.TurnId && compiled.Request == requested.Request)));

        // The originals stay readable: the enormous message is still in the journal's store, byte for byte.
        TurnStarted second = events.OfType<TurnStarted>().Last();
        await using Stream stored = await bench.Writer.Blobs.OpenReadAsync(second.Prompt, Ct);
        using var reader = new StreamReader(stored);
        Assert.Equal(enormous, await reader.ReadToEndAsync(Ct));
    }

    /// <summary>The newest tool result of the listing: the build log, read last; only a tool result can be leased.</summary>
    private static string Leasable(ModelRequest request) =>
        Regex.Match(request.Messages.OfType<ToolResultMessage>().Last().Content, "\"id\":\"(?<id>art_[0-9a-f]{32})\",\"kind\":\"result\"", RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1)).Groups["id"].Value;

    /// <summary>Every id the summary instruction names, as the open items a summary must carry.</summary>
    private static string Ids(ModelRequest request) =>
        string.Join(',', Regex.Matches(((UserMessage)request.Messages[^1]).Text, "[a-z]{3}_[0-9a-f]{32}", RegexOptions.None, TimeSpan.FromSeconds(1)).Select(static match => "\"" + match.Value + "\"").Distinct(StringComparer.Ordinal));
}
