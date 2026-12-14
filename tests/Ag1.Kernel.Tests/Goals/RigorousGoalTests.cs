using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using Ag1.Tools.Data;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// The rigorous goal (2026-12-10): it pins the node profile's strength check besides its build and test, and the review last, so the
/// completion rules that already exist require a passed, current <c>node.strength</c> receipt and a passed review; the strength check is sent the files the goal wrote and the profile's
/// protected globs, and its receipt records what it measured. A goal that is not rigorous pins and journals what it did before, and a
/// rigorous goal whose verifiers have no strength check starts and says so.
/// </summary>
public sealed class RigorousGoalTests
{
    private const string Package = """{"name":"calc","scripts":{"test":"node --test"}}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Rigorous => new("Make add correct", [], GoalMode.Direct, Rigorous: true);

    private static GoalSpec Ordinary => new("Make add correct", [], GoalMode.Direct);

    [Fact]
    public async Task A_rigorous_goal_cites_only_a_passed_current_strength_receipt_and_then_still_needs_its_review()
    {
        var strength = new Queue<(int Caught, StrengthChangeData[] Survivors)>(
        [
            (18, [new StrengthChangeData("src/calc.js", 1, "export const add = (a, b) => a + b;", "export const add = (a, b) => a - b;"), new StrengthChangeData("src/calc.js", 2, "x", "y")]),
            (20, []),
        ]);
        var model = new ReactiveModel(
            _ => Call("write", """{"path":"src/calc.js","content":"export const add = (a, b) => a + b;\n","expectedSha256":"absent"}"""),
            _ => NodeCheck("test"),
            requests => Complete(Receipts(requests)),
            _ => NodeCheck("strength"),
            requests => Complete(Receipts(requests)),
            _ => NodeCheck("strength"),
            requests => Complete([Receipts(requests)[0], Receipts(requests)[2]]),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await NodeAsync(bench, model);
        var sent = new List<(JsonElement Arguments, int TimeoutMs)>();
        bench.Tools.On("check", call =>
        {
            sent.Add((call.Arguments.Clone(), call.Call.TimeoutMs));
            return string.Equals(call.Arguments.GetProperty("kind").GetString(), "strength", StringComparison.Ordinal)
                ? StrengthAsync(call, strength.Dequeue())
                : ScriptedToolHost.RunAsync(call, "# pass 3\n# fail 0\n", exitCode: 0);
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Rigorous, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
        Assert.True(started.Rigorous);
        Assert.Equal<string>(["node.test", "node.strength", "review"], [.. started.Verifiers.Select(static pinned => pinned.VerifierId)]);
        Assert.Equal([VerifierKind.Strength, VerifierKind.Review], [started.Verifiers[1].Kind, started.Verifiers[2].Kind]);

        Assert.Equal([CommitRejection.VerifierUnmet, CommitRejection.EvidenceMissing, CommitRejection.VerifierUnmet], events.OfType<GoalCommitRejected>().Select(static rejected => rejected.Reason));
        Assert.Contains("these pinned verifiers have no cited receipt that passed or that the baseline subtracts: node.strength, review", Result(model, 3), StringComparison.Ordinal);

        VerificationRecorded[] measured = [.. events.OfType<VerificationRecorded>().Where(static receipt => receipt.Kind == VerifierKind.Strength)];
        Assert.Equal([VerificationStatus.Failed, VerificationStatus.Passed], measured.Select(static receipt => receipt.Status));
        Assert.Equal(new StrengthResults(18, 20, 20, [new StrengthSurvivor("src/calc.js", 1, "export const add = (a, b) => a + b;", "export const add = (a, b) => a - b;"), new StrengthSurvivor("src/calc.js", 2, "x", "y")]), measured[0].Strength);
        Assert.Equal(new StrengthResults(20, 20, 20, []), measured[1].Strength);
        Assert.Contains("src/calc.js:1\n  before: export const add = (a, b) => a + b;\n  after:  export const add = (a, b) => a - b;", Result(model, 4), StringComparison.Ordinal);

        // The failed strength receipt is refused as evidence; with the passed one, the goal still waits for its review.
        Assert.Equal(3, events.OfType<GoalCommitRejected>().Count());
        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Contains("baseline subtracts: review", Result(model, 7), StringComparison.Ordinal);
        Assert.Contains("review: no receipt yet - run check {\"kind\":\"review\"}", Result(model, 7), StringComparison.Ordinal);

        // The check was sent the goal's own write and the profile's protected globs; a test check was sent neither.
        (JsonElement strengthCall, int timeoutMs) = sent.First(static call => string.Equals(call.Arguments.GetProperty("kind").GetString(), "strength", StringComparison.Ordinal));
        Assert.Equal<string?>(["src/calc.js"], [.. strengthCall.GetProperty("focus").EnumerateArray().Select(static path => path.GetString())]);
        Assert.Contains("**/*.test.*", strengthCall.GetProperty("protect").EnumerateArray().Select(static glob => glob.GetString()), StringComparer.Ordinal);
        Assert.Equal(900_000, timeoutMs);
        Assert.False(sent[0].Arguments.TryGetProperty("focus", out _));
        Assert.Equal(300_000, sent[0].TimeoutMs);
    }

    [Fact]
    public async Task A_strength_receipt_from_before_a_later_edit_is_stale_and_refused_with_the_check_to_run_again()
    {
        var model = new ReactiveModel(
            _ => Call("write", """{"path":"src/calc.js","content":"export const add = (a, b) => a + b;\n","expectedSha256":"absent"}"""),
            _ => NodeCheck("strength"),
            _ => Call("write", """{"path":"src/more.js","content":"export const one = 1;\n","expectedSha256":"absent"}"""),
            _ => NodeCheck("test"),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await NodeAsync(bench, model);
        bench.Tools.On("check", call => string.Equals(call.Arguments.GetProperty("kind").GetString(), "strength", StringComparison.Ordinal)
            ? StrengthAsync(call, (20, []))
            : ScriptedToolHost.RunAsync(call, "# pass 3\n# fail 0\n", exitCode: 0));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Rigorous, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(VerificationStatus.Passed, Assert.Single(events.OfType<VerificationRecorded>(), static receipt => receipt.Kind == VerifierKind.Strength).Status);
        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Empty(events.OfType<GoalCommitting>());
        Assert.Contains("(node.strength): run check {\"kind\":\"strength\",\"verifier\":\"node\"} again", Result(model, 5), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_goal_that_is_not_rigorous_pins_and_journals_what_it_did_before()
    {
        var model = new ReactiveModel(_ => NodeCheck("strength"), _ => ModelScript.Say("Waiting."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await NodeAsync(bench, model);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Ordinary, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
        Assert.Null(started.Rigorous);
        Assert.Equal<string>(["node.test"], [.. started.Verifiers.Select(static pinned => pinned.VerifierId)]);
        string payload = Encoding.UTF8.GetString(EventRegistry.Encode(started));
        Assert.DoesNotContain("rigorous", payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("strength", payload, StringComparison.OrdinalIgnoreCase);
        string tail = model.Requests[0].Messages.OfType<Contracts.Model.TailMessage>().Last().Text;
        Assert.DoesNotContain("rigorous", tail, StringComparison.OrdinalIgnoreCase);

        // Outside a rigorous goal no strength check can be named: node has no such verifier.
        Assert.Empty(events.OfType<VerificationRecorded>());
        Assert.Contains("node.strength", Result(model, 1), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_rigorous_goal_whose_verifiers_have_no_strength_check_starts_and_says_none_applies()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Working."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Rigorous, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
        Assert.True(started.Rigorous);
        Assert.Equal<string>(["dotnet.build", "dotnet.test", "review"], [.. started.Verifiers.Select(static pinned => pinned.VerifierId)]);
        string tail = model.Requests[0].Messages.OfType<Contracts.Model.TailMessage>().Last().Text;
        Assert.Contains("rigorous: no strength check applies to this workspace's verifiers (only node has one), so this goal is judged by its other verifiers alone; then, once every other check passes, check {\"kind\":\"review\"}", tail, StringComparison.Ordinal);
    }

    private static IReadOnlyList<ModelEvent> NodeCheck(string kind) => Call("check", $$"""{"kind":"{{kind}}","verifier":"node"}""");

    /// <summary>
    /// An edit made on a file changed since it was read (2026-12-11) carries one note, and a rigorous goal's transcript shows it once:
    /// the dry run's result, which carries it too, is never put into the conversation, and every later request repeats the one result.
    /// </summary>
    [Fact]
    public async Task In_a_rigorous_goal_the_note_on_an_edit_of_a_changed_file_appears_once_in_the_transcript()
    {
        const string Note = "had changed since this session last read or wrote it; the edit was made where each old text occurs once.";
        KernelBench? held = null;
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"src/calc.js"}"""),
            _ =>
            {
                held!.Tools.Files["src/calc.js"] = "export const add = (a, b) => a - b;\n// formatted\n";
                return Call("edit", """{"path":"src/calc.js","edits":[{"oldText":"a - b","newText":"a + b"}]}""");
            },
            _ => ModelScript.Say("Edited."),
            _ => ModelScript.Say("Still here."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        held = bench;
        await NodeAsync(bench, model);
        bench.Tools.Edits();
        bench.Tools.Files["src/calc.js"] = "export const add = (a, b) => a - b;\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Rigorous, Ct);

        Assert.Equal("export const add = (a, b) => a + b;\n// formatted\n", bench.Tools.Files["src/calc.js"]);
        Assert.True(model.Requests.Count >= 3);
        foreach (ModelRequest request in model.Requests.Skip(2))
        {
            string transcript = string.Concat(request.Messages.OfType<ToolResultMessage>().Select(static result => result.Content));
            Assert.Equal(1, CountOf(transcript, Note));
        }
    }

    private static int CountOf(string text, string part)
    {
        int count = 0;
        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static async Task NodeAsync(KernelBench bench, ReactiveModel model)
    {
        await AutonomousAsync(bench, model, "npm.cmd");
        bench.Tools.Environment = bench.Tools.Environment with { Interpreters = [.. bench.Tools.Environment.Interpreters, ScriptedToolHost.Pinned("cmd", "C:/Windows/System32/cmd.exe")] };
        bench.Tools.Files["package.json"] = Package;
    }

    /// <summary>A strength check's answer as the tool host gives it: its report on the output stream and what it measured in its data.</summary>
    private static async ValueTask<ToolHostResult> StrengthAsync(ScriptedCall call, (int Caught, StrengthChangeData[] Survivors) measured)
    {
        int exit = measured.Caught >= 18 && measured.Survivors.Length == 0 ? 0 : 1;
        var summary = new StrengthSummary(measured.Caught, 20, 20, measured.Survivors, 1, 1, "seed", 1_000);
        var data = new StrengthData("node", exit, false, false, 0, string.Empty, string.Empty, summary);
        byte[] report = Encoding.UTF8.GetBytes(data.Render());
        await call.Output.WriteAsync(new ToolOutputChunk(ToolStreams.Output, report, Seq: 0), call.Cancellation);
        data = data with { OutputBytes = report.Length, OutputSha256 = Convert.ToHexStringLower(SHA256.HashData(report)), Tail = Encoding.UTF8.GetString(report) };
        return ScriptedToolHost.Result(
            ToolStatus.Succeeded,
            new ToolReceipt("check", EffectCertainty.Committed, null, null, [new StreamSummary(ToolStreams.Output, report.Length, new Sha256Digest(SHA256.HashData(report)))], ToolJson.WriteData(data)),
            exit);
    }
}
