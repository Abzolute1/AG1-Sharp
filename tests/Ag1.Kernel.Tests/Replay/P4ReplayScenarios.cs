using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Replay;

/// <summary>
/// The P4 scenarios whose transcripts are <c>fixtures/transcripts/p4-*.jsonl</c> (plan revision 56, D2). Every call
/// has an id of its own scenario's numbering, so that a scenario's requests are the same whatever ran before it.
/// </summary>
internal static class P4ReplayScenarios
{
    private const string Readme = "# Calc\nA small calculator library.\n";
    private const string Broken = "namespace Calc;\n\npublic static class Calculator\n{\n    public static int Add(int a, int b) => a - b;\n}\n";
    private const string Fixed = "namespace Calc;\n\npublic static class Calculator\n{\n    public static int Add(int a, int b) => a + b;\n}\n";

    public static IReadOnlyList<P4ReplayScenario> All { get; } =
    [
        Prompted("task-state-decision", ["Note what we decided."], End("task_state"),
            _ => C(1, "task_state", """{"op":"add","kind":"decision","statement":"Use the cache.","reason":"It is faster."}"""),
            _ => Say("Noted.")).Also(EveryTool),
        Prompted("todo-add-and-start", ["Plan the work."], End("todo", "todo"),
            _ => C(1, "todo", """{"op":"add","text":"Read the notes."}"""),
            requests => C(2, "todo", "{\"op\":\"update\",\"id\":\"" + Id(requests, "tdo") + "\",\"status\":\"in_progress\"}"),
            _ => Say("Started.")),
        Goal("goal-direct-complete", new GoalSpec("Make Calc.Add add, so that the tests pass", [], GoalMode.Direct), WrittenAndCompleted,
            _ => C(1, "write", Write(Fixed)),
            _ => C(2, "check", """{"kind":"build","verifier":"dotnet"}"""),
            _ => C(3, "check", """{"kind":"test","verifier":"dotnet"}"""),
            requests => C(4, "complete", "{\"summary\":\"Add adds; the tests pass.\",\"evidence\":[" + string.Join(',', CompletionBench.Receipts(requests).Select(static id => "\"" + id + "\"")) + "]}"),
            _ => Say("Done.")),
        Prompted("task-state-unsourced-fact", ["Record the fact."], Fails("task_state"),
            _ => C(1, "task_state", """{"op":"add","kind":"fact","statement":"The build takes two minutes."}"""),
            _ => Say("A fact needs a source.")).Also(EveryTool),
        Prompted("task-state-focus", ["Set the focus."], End("task_state"),
            _ => C(1, "task_state", """{"op":"set_focus","objective":"Make the build faster.","next_action":"Measure the cache."}"""),
            _ => Say("Focused.")).Also(EveryTool),
        Prompted("task-state-resolve", ["Assume, then resolve."], End("task_state", "task_state"),
            _ => C(1, "task_state", """{"op":"add","kind":"assumption","statement":"The cache is warm."}"""),
            requests => C(2, "task_state", "{\"op\":\"resolve\",\"id\":\"" + Id(requests, "ent") + "\"}"),
            _ => Say("Resolved.")).Also(EveryTool),
        Prompted("task-state-get", ["Show the task state."], End("task_state", "task_state"),
            _ => C(1, "task_state", """{"op":"add","kind":"hypothesis","statement":"Add subtracts.","confidence":"medium"}"""),
            _ => C(2, "task_state", """{"op":"get"}"""),
            _ => Say("One hypothesis.")).Also(EveryTool),
        Prompted("todo-unknown-item", ["Finish the item."], Fails("todo"),
            _ => C(1, "todo", """{"op":"update","id":"tdo_0000000000000000000000000000beef","status":"done"}"""),
            _ => Say("There is no such item.")),
        Prompted("todo-done", ["Do the item."], End("todo", "todo"),
            _ => C(1, "todo", """{"op":"add","text":"Fix Add."}"""),
            requests => C(2, "todo", "{\"op\":\"update\",\"id\":\"" + Id(requests, "tdo") + "\",\"status\":\"done\"}"),
            _ => Say("Done.")),
        Prompted("memory-workspace", ["Remember how the tests run."], End("memory"),
            _ => C(1, "memory", """{"op":"add","scope":"workspace","kind":"decision","text":"Tests run with --no-build.","component":"build"}"""),
            _ => Say("Remembered.")),
        Prompted("memory-user-approved", ["Remember my style."], End("memory"),
            _ => C(1, "memory", """{"op":"add","scope":"user","kind":"style","text":"Short commit subjects."}"""),
            _ => Say("Remembered.")).Also(static bench => bench.Presenter.Approve()),
        Prompted("memory-user-declined", ["Remember my style."], Denied("memory"),
            _ => C(1, "memory", """{"op":"add","scope":"user","kind":"style","text":"Short commit subjects."}"""),
            _ => Say("You declined, so I did not remember it.")).Also(static bench => bench.Presenter.Deny()),
        Prompted("episode-failed", ["Try the cache fix."], End("episode", "episode"),
            _ => C(1, "episode", """{"op":"open","title":"Fix the flaky cache test"}"""),
            _ => C(2, "episode", """{"op":"close","outcome":"failed"}"""),
            _ => Say("It did not work.")).Also(EveryTool),
        Prompted("episode-one-open", ["Open two."], Fails("episode"),
            _ => C(1, "episode", """{"op":"open","title":"Fix the flaky cache test"}"""),
            _ => C(2, "episode", """{"op":"open","title":"A second one"}"""),
            _ => Say("Only one is open at a time.")).Also(EveryTool),
        Prompted("artifact-list", ["Read the notes and list what is stored."], End("read", "artifact"),
            _ => C(1, "read", """{"path":"notes.txt"}"""),
            _ => C(2, "artifact", """{"op":"list"}"""),
            _ => Say("One stored result.")).Also(Notes),
        Prompted("artifact-read-page", ["Read the notes again from the store."], End("read", "artifact", "artifact"),
            _ => C(1, "read", """{"path":"notes.txt"}"""),
            _ => C(2, "artifact", """{"op":"list"}"""),
            requests => C(3, "artifact", "{\"op\":\"read\",\"id\":\"" + Id(requests, "art") + "\",\"length\":4096}"),
            _ => Say("Read.")).Also(Notes),
        Prompted("artifact-search", ["Find line 150."], End("read", "artifact"),
            _ => C(1, "read", """{"path":"notes.txt"}"""),
            _ => C(2, "artifact", """{"op":"search","query":"LINE 150 OF"}"""),
            _ => Say("Found.")).Also(Notes),
        Prompted("artifact-lease-release", ["Keep the notes in view, then let go."], End("read", "artifact", "artifact", "artifact"),
            _ => C(1, "read", """{"path":"notes.txt"}"""),
            _ => C(2, "artifact", """{"op":"list"}"""),
            requests => C(3, "artifact", "{\"op\":\"lease\",\"id\":\"" + Id(requests, "art") + "\",\"minutes\":30}"),
            requests => C(4, "artifact", "{\"op\":\"release\",\"id\":\"" + ReactiveModel.Ids(requests[^2], "art")[0] + "\"}"),
            _ => Say("Released.")).Also(Notes),
        Prompted("source-capsule", ["Show the line."], End("source_context"),
            _ => C(1, "source_context", """{"excerpts":[{"path":"src/Calc.cs","start":5,"end":5}]}"""),
            _ => Say("Add subtracts.")).Also(Capsule).Also(EveryTool),
        Prompted("check-build", ["Does it build?"], End("check"),
            _ => C(1, "check", """{"kind":"build","verifier":"dotnet"}"""),
            _ => Say("It builds.")).Also(EveryTool),
        Prompted("check-test-failing", ["Do the tests pass?"], Ends<VerificationRecorded>(),
            _ => C(1, "check", """{"kind":"test","verifier":"dotnet"}"""),
            _ => Say("One test fails.")).Also(static bench => bench.Tools.On("check", static call => Testing.Tools.ScriptedToolHost.RunAsync(call, "failed Calc.Tests.CalcTests.Two_and_two_make_four (2ms)\n", exitCode: 1))).Also(EveryTool),
        Goal("goal-evidence-refused", new GoalSpec("Make Calc.Add add, so that the tests pass", [], GoalMode.Direct), NotCompleted,
            _ => C(1, "write", Write(Fixed)),
            _ => C(2, "complete", "{\"summary\":\"Done.\",\"evidence\":[\"" + CompletionBench.Nowhere + "\"]}"),
            _ => Say("The completion needs a passing check.")),
        Goal("goal-plan-first", new GoalSpec("Make Calc.Add add, so that the tests pass", [], GoalMode.PlanFirst), PlannedAndCompleted,
            _ => C(1, "read", """{"path":"src/Calc.cs"}"""),
            _ => C(2, "write", Write(Fixed)),
            _ => C(3, "submit_plan", """{"op":"add","items":[{"text":"Replace the minus with a plus","produces":["src/Calc.cs"],"verifier":"dotnet.test"}]}"""),
            _ => C(4, "submit_plan", """{"op":"submit","title":"Make Add add"}"""),
            _ => C(5, "write", Write(Fixed)),
            _ => C(6, "check", """{"kind":"build","verifier":"dotnet"}"""),
            _ => C(7, "check", """{"kind":"test","verifier":"dotnet"}"""),
            _ => C(8, "todo", """{"op":"update","match_text":"S1: Replace the minus with a plus","status":"done"}"""),
            requests => C(9, "complete", "{\"summary\":\"Add adds; the tests pass.\",\"evidence\":[" + string.Join(',', CompletionBench.Receipts(requests).Select(static id => "\"" + id + "\"")) + "]}"),
            _ => Say("Done.")).Also(static bench => bench.Presenter.Approve()),
        Goal("goal-budget-exhausted", new GoalSpec("Read every log", [], GoalMode.Direct, Budgets: GoalSpec.DefaultBudgets with { ModelRequests = 6 }), Stalled(StallReason.BudgetExhausted),
            [.. Enumerable.Range(1, 10).Select(static log => Step(_ => C(log, "read", "{\"path\":\"logs/" + log.ToString(CultureInfo.InvariantCulture) + ".md\"}")))]).Also(Logs),
        Goal("goal-repetition", new GoalSpec("Make the tests pass", [], GoalMode.Direct), Stalled(StallReason.Repetition, StallReason.NoProgress),
            [.. Enumerable.Range(1, 6).Select(static step => Step(_ => C(step, "shell", """{"command":"dotnet test"}"""))), Step(_ => Say("Still failing."))]).Also(FailingShell),
        Prompted("shell-command", ["List the files."], End("shell"),
            _ => C(1, "shell", """{"command":"Get-ChildItem -Name"}"""),
            _ => Say("Four files.")).Also(Shell),
        Prompted("job-start-status", ["Build in the background."], End("job", "job"),
            _ => C(1, "job", """{"action":"start","command":"dotnet build"}"""),
            requests => C(2, "job", "{\"action\":\"status\",\"jobId\":\"" + JobId(requests[^1].Messages.OfType<ToolResultMessage>().Last().Content) + "\"}"),
            _ => Say("It is running.")).Also(Jobs),
        Prompted("subagent-explore", ["Find what the readme says."], End("task"),
            _ => C(1, "task", """{"profile":"explore","prompt":"Read README.md and say what the library is."}"""),
            _ => C(2, "read", """{"path":"README.md"}"""),
            _ => Say("A small calculator library."),
            _ => Say("The readme says it is a small calculator library.")),
        Prompted("episode-completed-unverified", ["Close the episode as done."], Fails("episode"),
            _ => C(1, "episode", """{"op":"open","title":"Make Add add"}"""),
            _ => C(2, "episode", """{"op":"close","outcome":"completed"}"""),
            _ => Say("A completed episode needs a passing check.")).Also(EveryTool),
        Prompted("lease-kept-in-view", ["Keep the notes in view while you read on."], End("read", "artifact", "artifact", "read", "read"),
            _ => C(1, "read", """{"path":"notes.txt"}"""),
            _ => C(2, "artifact", """{"op":"list"}"""),
            requests => C(3, "artifact", "{\"op\":\"lease\",\"id\":\"" + Id(requests, "art") + "\"}"),
            _ => C(4, "read", """{"path":"README.md"}"""),
            _ => C(5, "read", """{"path":"src/Calc.cs"}"""),
            _ => Say("Read, with the notes in view.")).Also(Notes),
        Prompted("rehydrated-page", ["Read the notes again from the store, then the logs."], Rehydrated,
            [
                Step(_ => C(1, "read", """{"path":"notes.txt"}""")),
                Step(_ => C(2, "artifact", """{"op":"list"}""")),
                Step(requests => C(3, "artifact", "{\"op\":\"read\",\"id\":\"" + Id(requests, "art") + "\",\"length\":32768}")),
                .. Enumerable.Range(1, 40).Select(static log => Step(_ => C(3 + log, "read", "{\"path\":\"logs/" + log.ToString(CultureInfo.InvariantCulture) + ".txt\"}"))),
                Step(_ => Say("Done.")),
            ]).Also(Pressure),
        Prompted("repo-status", ["What changed?"], End("repo"),
            _ => C(1, "repo", """{"action":"status"}"""),
            _ => Say("notes.txt is modified.")).Also(static bench =>
            {
                bench.Tools.Toolchain["git.exe"] = Testing.Tools.ScriptedToolHost.Pinned("program:git.exe", "C:/toolchains/git.exe");
                bench.Tools.On("repo", static call => ValueTask.FromResult(Testing.Tools.ScriptedToolHost.Succeeded(call, """{"action":"status","exitCode":0,"head":"## main\n M notes.txt\n","outputBytes":21,"outputSha256":"00","timedOut":false,"outputLimit":false}""")));
            }),
        Prompted("multi-turn-cognition", ["Plan it.", "Now note the decision."], End("todo", "task_state"),
            _ => C(1, "todo", """{"op":"add","text":"Fix Add."}"""),
            _ => Say("Planned."),
            _ => C(2, "task_state", """{"op":"add","kind":"decision","statement":"Fix Add before the docs."}"""),
            _ => Say("Noted.")).Also(EveryTool),
    ];

    private static Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>> Step(Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>> step) => step;

    private static P4ReplayScenario Also(this P4ReplayScenario scenario, Action<KernelBench> more) => scenario with
    {
        Setup = async bench =>
        {
            await scenario.Setup(bench);
            more(bench);
        },
    };

    /// <summary>
    /// Every tool shown, as before the list followed the session's goal (row D-P8-102): these scenarios record a tool's own rules in a
    /// session that has no goal, and keep that meaning.
    /// </summary>
    private static void EveryTool(KernelBench bench) => bench.Options = bench.Options with { ShowsEveryTool = true };

    /// <summary>A large file, whose read is stored as an artifact.</summary>
    private static void Notes(KernelBench bench) =>
        bench.Tools.Files["notes.txt"] = string.Join('\n', Enumerable.Range(1, 600).Select(static n => string.Create(CultureInfo.InvariantCulture, $"line {n} of the notes")));

    /// <summary>A window of 80,000 tokens, notes of 2,000 lines and 40 small logs: the page read back is what R1 reduces (E3).</summary>
    private static void Pressure(KernelBench bench)
    {
        bench.Options = bench.Options with { Context = new Kernel.Context.Compiler.CompilerOptions(80_000) };
        bench.Tools.Files["notes.txt"] = string.Join('\n', Enumerable.Range(1, 2_000).Select(static n => string.Create(CultureInfo.InvariantCulture, $"notes line {n} with some text to fill it")));
        for (int log = 1; log <= 40; log++)
        {
            bench.Tools.Files["logs/" + log.ToString(CultureInfo.InvariantCulture) + ".txt"] = string.Join('\n', Enumerable.Range(1, 12).Select(n => string.Create(CultureInfo.InvariantCulture, $"log {log} line {n} with some text to fill it")));
        }
    }

    /// <summary>The page read back was reduced with no artifact of its own, and nothing was summarised.</summary>
    private static void Rehydrated(IReadOnlyList<EventPayload> events)
    {
        Assert.DoesNotContain(events.OfType<ArtifactRecorded>(), static artifact => artifact.Tool is "artifact");
        Assert.Contains(events.OfType<ContextReduced>().SelectMany(static reduced => reduced.Entries), static entry => entry.Rung == Rung.ResultStub);
        Assert.Empty(events.OfType<CompactionActivated>());
    }

    private static void Logs(KernelBench bench)
    {
        for (int log = 1; log <= 10; log++)
        {
            bench.Tools.Files["logs/" + log.ToString(CultureInfo.InvariantCulture) + ".md"] = "entry " + log.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>The capsule of line 5 of <c>src/Calc.cs</c>, as the tool host returns it.</summary>
    private static void Capsule(KernelBench bench)
    {
        string digest = Testing.Tools.ScriptedToolHost.Hex(Testing.Tools.ScriptedToolHost.DigestOf(Broken));
        bench.Tools.On("source_context", call => ValueTask.FromResult(Testing.Tools.ScriptedToolHost.Succeeded(call, "{\"excerpts\":[{\"path\":\"src/Calc.cs\",\"status\":\"current\",\"file\":\"file:src/Calc.cs@sha256:" + digest + "\",\"lines\":\"5-5\",\"text\":\"    public static int Add(int a, int b) => a - b;\",\"truncated\":false}],\"chars\":46}")));
    }

    /// <summary>PowerShell and <c>dotnet</c> pinned, so that a command runs.</summary>
    private static void Shell(KernelBench bench) =>
        bench.Tools.Environment = new([Domain.Containment.ContainmentTier.ReadOnly, Domain.Containment.ContainmentTier.Write], [new Testing.Tools.ScriptedToolHost().Environment.Interpreters[0], CheckBench.Pin("dotnet.exe")]);

    private static void FailingShell(KernelBench bench)
    {
        Shell(bench);
        bench.Tools.On("shell", static call => Testing.Tools.ScriptedToolHost.RunAsync(call, "1 failed: Two_and_two_make_four\n", exitCode: 1));
    }

    /// <summary>The scripted tool host's answers to <c>job</c>: started, then running.</summary>
    private static void Jobs(KernelBench bench)
    {
        Shell(bench);
        bench.Tools.On("job", static call =>
        {
            string arguments = System.Text.Encoding.UTF8.GetString(call.Call.ArgsCanonical.Span);
            string action = arguments.Contains("\"action\":\"start\"", StringComparison.Ordinal) ? "start" : "status";
            return ValueTask.FromResult(Testing.Tools.ScriptedToolHost.Succeeded(call, "{\"action\":\"" + action + "\",\"jobId\":\"" + JobId(arguments) + "\",\"state\":\"running\",\"pid\":4242,\"outputBytes\":0,\"tail\":\"\"}", action is "start" ? Domain.StateMachines.EffectCertainty.Committed : Domain.StateMachines.EffectCertainty.None));
        });
    }

    private static string JobId(string text) => System.Text.RegularExpressions.Regex.Match(text, "job_[0-9a-f]{32}", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)).Value;

    private static void NotCompleted(IReadOnlyList<EventPayload> events)
    {
        Assert.Empty(events.OfType<GoalCompleted>());
        Assert.Single(events.OfType<GoalStarted>());
    }

    /// <summary>The write during planning was denied, the plan was accepted, and the goal completed with its fix written.</summary>
    private static void PlannedAndCompleted(IReadOnlyList<EventPayload> events)
    {
        // The write while planning is refused as a tool not shown then (2026-12-10).
        Assert.Contains(events.OfType<OpProposed>(), static proposed => proposed.Kind is "write.refused");
        WrittenAndCompleted(events);
    }

    /// <summary>The fix was written (one write of the model succeeded) and the goal completed.</summary>
    private static void WrittenAndCompleted(IReadOnlyList<EventPayload> events)
    {
        HashSet<Domain.Ids.OperationId> succeeded = [.. events.OfType<OpSucceeded>().Select(static done => done.OperationId)];
        Assert.Single(events.OfType<OpProposed>(), proposed => proposed.Kind is "write" && succeeded.Contains(proposed.OperationId));
        Assert.Single(events.OfType<GoalCompleted>());
    }

    /// <summary>A call of <paramref name="tool"/> was refused: its operation failed.</summary>
    private static Action<IReadOnlyList<EventPayload>> Fails(string tool) => events =>
    {
        HashSet<Domain.Ids.OperationId> failed = [.. events.OfType<OpFailed>().Select(static done => done.OperationId)];
        Assert.Contains(events.OfType<OpProposed>().Where(proposed => string.Equals(proposed.Kind, tool, StringComparison.Ordinal)), proposed => failed.Contains(proposed.OperationId));
    };

    private static Action<IReadOnlyList<EventPayload>> Denied(string tool) => events =>
    {
        HashSet<Domain.Ids.OperationId> denied = [.. events.OfType<OpDenied>().Select(static done => done.OperationId)];
        Assert.Contains(events.OfType<OpProposed>().Where(proposed => string.Equals(proposed.Kind, tool, StringComparison.Ordinal)), proposed => denied.Contains(proposed.OperationId));
    };

    private static Action<IReadOnlyList<EventPayload>> Stalled(params StallReason[] reasons) => events =>
        Assert.Contains(Assert.Single(events.OfType<GoalStalled>()).Reason, reasons);

    public static P4ReplayScenario Named(string name) => All.Single(scenario => string.Equals(scenario.Name, name, StringComparison.Ordinal));

    private static P4ReplayScenario Prompted(string name, string[] prompts, Action<IReadOnlyList<EventPayload>> end, params Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] steps) =>
        new(name, static bench => SampleAsync(bench, SessionMode.Autonomous), async (_, session, token) =>
        {
            foreach (string prompt in prompts)
            {
                await session.PromptAsync(prompt, token);
            }
        }, steps, end);

    private static P4ReplayScenario Goal(string name, GoalSpec goal, Action<IReadOnlyList<EventPayload>> end, params Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] steps) =>
        new(name, static bench => SampleAsync(bench, SessionMode.Autonomous), (_, session, token) => session.StartGoalAsync(goal, token), steps, end);

    /// <summary>The sample workspace: a .NET project whose Add subtracts, its tests, and the pinned <c>dotnet</c>.</summary>
    private static async Task SampleAsync(KernelBench bench, SessionMode mode)
    {
        bench.Tools.Files["README.md"] = Readme;
        bench.Tools.Files["App.csproj"] = "<Project Sdk=\"Microsoft.NET.Sdk\" />\n";
        bench.Tools.Files["src/Calc.cs"] = Broken;
        bench.Tools.Files["tests/CalcTests.cs"] = "public class CalcTests { }\n";
        bench.Tools.Environment = CheckBench.Environment("dotnet.exe");
        await bench.SetModeAsync(mode);
    }

    /// <summary>A write of <c>src/Calc.cs</c> over the file as the workspace first holds it.</summary>
    private static string Write(string content) =>
        "{\"path\":\"src/Calc.cs\",\"content\":\"" + Escaped(content) + "\",\"expectedSha256\":\"" + Testing.Tools.ScriptedToolHost.Hex(Testing.Tools.ScriptedToolHost.DigestOf(Broken)) + "\"}";

    private static string Escaped(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);

    private static IReadOnlyList<ModelEvent> C(int id, string tool, string arguments) => ModelScript.Call(("c" + id.ToString(CultureInfo.InvariantCulture), tool, arguments));

    private static IReadOnlyList<ModelEvent> Say(string text) => ModelScript.Say(text);

    private static string Id(IReadOnlyList<ModelRequest> requests, string family) => ReactiveModel.Ids(requests[^1], family)[0];

    /// <summary>The model's calls of <paramref name="tools"/> all succeeded, one operation each in that order, and no operation failed or was denied.</summary>
    private static Action<IReadOnlyList<EventPayload>> End(params string[] tools) => events =>
    {
        HashSet<Domain.Ids.OperationId> succeeded = [.. events.OfType<OpSucceeded>().Select(static done => done.OperationId)];
        Assert.Equal(tools, events.OfType<OpProposed>().Where(proposed => tools.Contains(proposed.Kind, StringComparer.Ordinal)).Select(static proposed => proposed.Kind), StringComparer.Ordinal);
        Assert.All(events.OfType<OpProposed>().Where(proposed => tools.Contains(proposed.Kind, StringComparer.Ordinal)), proposed => Assert.Contains(proposed.OperationId, succeeded));
        Assert.Empty(events.OfType<OpFailed>());
        Assert.Empty(events.OfType<OpDenied>());
    };

    private static Action<IReadOnlyList<EventPayload>> Ends<T>()
        where T : EventPayload => static events => Assert.Single(events.OfType<T>());
}
