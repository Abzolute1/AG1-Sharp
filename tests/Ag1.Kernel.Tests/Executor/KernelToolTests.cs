using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The Kernel tools of P4 step 2 (design spec P4.4 contracts 2 and 3; plan revision 36, K1 to K5): <c>task_state</c>
/// and <c>todo</c> run in the Kernel, every step journaled as for any tool and their events settled in the batch of
/// <c>op.succeeded</c>; no tool host is asked; what the journal refuses fails the call with the journal's code and
/// stores nothing; a <c>file:</c> reference is checked against the file by a contained dry run; the tail shows the
/// focus and the todo items still to do.
/// </summary>
public sealed class KernelToolTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_task_state_entry_settles_with_its_operation_and_no_tool_host_is_asked()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("t1", "task_state", """{"op":"add","kind":"hypothesis","statement":"The cache is stale.","confidence":"medium"}""")),
            ModelScript.Say("Noted."));
        bench.ShowEveryTool();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("think", Ct);

        Assert.Empty(bench.Tools.Calls);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OpProposed proposed = Assert.Single(events.OfType<OpProposed>());
        Assert.Equal("task_state", proposed.Kind);
        int added = IndexOf<TaskAdded>(events);
        Assert.IsType<OpSucceeded>(events[added + 1]);
        TaskAdded entry = (TaskAdded)events[added];
        Assert.Equal((TaskEntryKind.Hypothesis, "The cache is stale.", (Confidence?)Confidence.Medium), (entry.Kind, entry.Statement, entry.Confidence));
        string result = LastResult(bench.Model.Requests[^1]);
        Assert.Contains($"\"id\":\"{entry.EntryId}\"", result, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"hypothesis\"", result, StringComparison.Ordinal);
        Assert.Contains("\"status\":\"active\"", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_kinds_task_state_refuses_without_a_source_are_the_kinds_its_description_says_cite_one()
    {
        // The handoff's polish list (10.46): the description named facts, results and failures, but observations and constraints are
        // refused without a source too, so a model that followed it had its note refused.
        string[] kinds = ["fact", "observation", "hypothesis", "decision", "constraint", "assumption", "result", "failure"];
        await using KernelBench bench = await KernelBench.CreateAsync(
            [.. kinds.Select((kind, index) => ModelScript.Call(("t" + index, "task_state", $$"""{"op":"add","kind":"{{kind}}","statement":"Noted as a {{kind}}."}"""))), ModelScript.Say("Noted.")]);
        bench.ShowEveryTool();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("think", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        TaskEntryKind[] recorded = [.. events.OfType<TaskAdded>().Select(static added => added.Kind)];
        string[] refused = [.. kinds.Where(kind => !recorded.Contains(Enum.Parse<TaskEntryKind>(kind, ignoreCase: true)))];
        Assert.Equal(["fact", "observation", "constraint", "result", "failure"], refused);
        string description = bench.Model.Requests[0].Tools.Single(static tool => string.Equals(tool.Name, "task_state", StringComparison.Ordinal)).Description;
        Assert.Contains("Facts, observations, constraints, results and failures cite a source", description, StringComparison.Ordinal);
        Assert.Contains("other kinds need none", description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_op_of_task_state_changes_the_state_as_it_says()
    {
        string first = string.Empty;
        string second = string.Empty;
        var model = new ReactiveModel(
            _ => Call("task_state", """{"op":"add","kind":"decision","statement":"Use the cache.","reason":"It is faster."}"""),
            requests => Call("task_state", """{"op":"add","kind":"assumption","statement":"The cache is warm."}""", first = Single(requests, "ent")),
            requests => Call("task_state", $$"""{"op":"update","id":"{{first}}","statement":"Use the new cache.","confidence":"high"}""", second = Single(requests, "ent")),
            _ => Call("task_state", $$"""{"op":"supersede","id":"{{second}}","by":"{{first}}"}"""),
            _ => Call("task_state", """{"op":"set_focus","objective":"Make the build faster.","next_action":"Measure the cache."}"""),
            _ => Call("task_state", """{"op":"get"}"""),
            _ => Call("task_state", $$"""{"op":"resolve","id":"{{first}}"}"""),
            _ => Call("task_state", """{"op":"get"}"""),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("plan", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(8, events.OfType<OpSucceeded>().Count());
        Assert.Equal(new TaskUpdated(Parse(first), "Use the new cache.", Confidence.High), Assert.Single(events.OfType<TaskUpdated>()));
        Assert.Equal(new TaskSuperseded(Parse(second), Parse(first)), Assert.Single(events.OfType<TaskSuperseded>()));
        Assert.Equal(new TaskFocusSet(Objective: "Make the build faster.", NextAction: "Measure the cache."), Assert.Single(events.OfType<TaskFocusSet>()));
        Assert.Equal(new TaskResolved(Parse(first)), Assert.Single(events.OfType<TaskResolved>()));

        // Before the resolve, get shows the one active entry as the update left it: the superseded one is not active.
        using JsonDocument before = JsonDocument.Parse(LastResult(model.Requests[6]));
        JsonElement active = Assert.Single(before.RootElement.GetProperty("entries").EnumerateArray().ToList());
        Assert.Equal(
            (first, "Use the new cache.", "high", "It is faster."),
            (active.GetProperty("id").GetString(), active.GetProperty("statement").GetString(), active.GetProperty("confidence").GetString(), active.GetProperty("reason").GetString()));

        // After it, get shows the active entries, of which none is left, and the focus.
        using JsonDocument got = JsonDocument.Parse(LastResult(model.Requests[^1]));
        Assert.Equal(0, got.RootElement.GetProperty("entries").GetArrayLength());
        Assert.Equal("Measure the cache.", got.RootElement.GetProperty("focus").GetProperty("next_action").GetString());
    }

    [Fact]
    public async Task What_the_journal_refuses_fails_the_call_with_its_code_and_stores_nothing()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(
                ("t1", "task_state", """{"op":"add","kind":"fact","statement":"The test passes."}"""),
                ("t2", "task_state", """{"op":"resolve","id":"ent_0000000000000000000000000000beef"}"""),
                ("t3", "task_state", """{"op":"resolve","id":"not an id"}"""),
                ("t4", "todo", """{"op":"update","id":"tdo_0000000000000000000000000000beef","status":"done"}""")),
            ModelScript.Say("Fine."));
        bench.ShowEveryTool();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("record it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<TaskAdded>());
        Assert.Empty(events.OfType<TaskResolved>());
        Assert.Empty(events.OfType<TodoUpdated>());
        Assert.Equal(
            [ErrorCodes.PayloadInvalid.Value, ErrorCodes.EntityNotFound.Value, ErrorCodes.ToolArgumentsInvalid.Value, ErrorCodes.EntityNotFound.Value],
            events.OfType<OpFailed>().Select(static failed => failed.ErrorCode),
            StringComparer.Ordinal);
        Assert.Empty(events.OfType<OpSucceeded>());
        Assert.Contains(ErrorCodes.PayloadInvalid.Value, string.Join("\n", Results(bench.Model.Requests[^1])), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_the_rules_forbid_a_call_fails_it_with_the_rules_code_and_the_tail_shows_the_blocker()
    {
        string hello = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("hello"));
        string failure = string.Empty;
        string decision = string.Empty;
        string one = string.Empty;
        string two = string.Empty;
        var model = new ReactiveModel(
            _ => Call("task_state", $$"""{"op":"add","kind":"failure","statement":"The build breaks.","sources":["file:notes.txt@sha256:{{hello}}"]}"""),
            requests => Call("task_state", """{"op":"add","kind":"decision","statement":"Pin the compiler."}""", failure = Single(requests, "ent")),
            requests => Call("task_state", $$"""{"op":"set_focus","blocker_id":"{{decision = Single(requests, "ent")}}"}"""),
            _ => Call("task_state", $$"""{"op":"set_focus","objective":"Fix the build.","blocker_id":"{{failure}}"}"""),
            _ => Call("task_state", $$"""{"op":"resolve","id":"{{decision}}"}"""),
            _ => Call("task_state", $$"""{"op":"resolve","id":"{{decision}}"}"""),
            _ => Call("todo", """{"op":"add","text":"One."}"""),
            requests => Call("todo", """{"op":"add","text":"Two."}""", one = Single(requests, "tdo")),
            requests => Call("todo", $$"""{"op":"update","id":"{{one}}","status":"in_progress"}""", two = Single(requests, "tdo")),
            _ => Call("todo", $$"""{"op":"update","id":"{{two}}","status":"in_progress"}"""),
            _ => ModelScript.Say("Blocked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        bench.ModelOverride = model;
        bench.Tools.Files["notes.txt"] = "hello";
        bench.Tools.On("digest", call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, Digests(bench, call.Arguments))));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("unblock", Ct);

        // A blocker that is not a failure and a second resolve are refused by the journal's preconditions. A second item set in
        // progress is no longer refused (D-P8-65): the one that was moves back to open in the same batch, so one item at most still is.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(
            [ErrorCodes.PreconditionViolated.Value, ErrorCodes.PreconditionViolated.Value],
            events.OfType<OpFailed>().Select(static failed => failed.ErrorCode),
            StringComparer.Ordinal);
        Assert.Equal(
            [(one, TodoStatus.InProgress), (one, TodoStatus.Open), (two, TodoStatus.InProgress)],
            events.OfType<TodoUpdated>().Select(updated => ("t" + (events.OfType<TodoAdded>().Select(static added => added.ItemId).ToList().IndexOf(updated.ItemId) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), updated.Status!.Value)));
        string tail = model.Requests[^1].Messages.OfType<TailMessage>().Last().Text;
        Assert.Contains($"<focus>\nobjective: Fix the build.\nblocker_id: {failure}\n</focus>", tail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_todo_list_that_is_full_refuses_one_more_item_with_the_capacity_code()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call([.. Enumerable.Range(1, 51).Select(static n => ("f" + n.ToString(System.Globalization.CultureInfo.InvariantCulture), "todo", $$"""{"op":"add","text":"Item {{n}}."}"""))]),
            ModelScript.Say("Full."));
        bench.ShowEveryTool();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("list everything", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(50, events.OfType<TodoAdded>().Count());
        Assert.Equal(ErrorCodes.ProjectionCapacity.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
    }

    [Fact]
    public async Task A_file_reference_is_checked_against_the_file_by_a_contained_dry_run()
    {
        string right = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("hello"));
        string wrong = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("goodbye"));
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(
                ("t1", "task_state", $$"""{"op":"add","kind":"fact","statement":"It says hello.","sources":["file:notes.txt@sha256:{{right}}"]}"""),
                ("t2", "task_state", $$"""{"op":"add","kind":"fact","statement":"It says goodbye.","sources":["file:notes.txt@sha256:{{wrong}}"]}"""),
                ("t3", "task_state", $$"""{"op":"add","kind":"fact","statement":"It is gone.","sources":["file:gone.txt@sha256:{{right}}"]}""")),
            ModelScript.Say("Checked."));
        bench.ShowEveryTool();
        bench.Tools.Files["notes.txt"] = "hello";
        bench.Tools.On("digest", call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, Digests(bench, call.Arguments))));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("cite it", Ct);

        Assert.Equal(3, bench.Tools.Calls.Count);
        Assert.All(bench.Tools.Calls, static call => Assert.Equal(("digest", ContainmentTier.ReadOnly), (call.Tool, call.Tier)));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(3, events.OfType<OpProposed>().Count(static proposed => string.Equals(proposed.Kind, "task_state.verify", StringComparison.Ordinal)));
        TaskAdded stored = Assert.Single(events.OfType<TaskAdded>());
        Assert.Equal(["file:notes.txt@sha256:" + right], stored.Sources, StringComparer.Ordinal);
        Assert.Equal(
            [ErrorCodes.ReferenceUnresolved.Value, ErrorCodes.ReferenceUnresolved.Value],
            events.OfType<OpFailed>().Select(static failed => failed.ErrorCode),
            StringComparer.Ordinal);
        string results = string.Join("\n", Results(bench.Model.Requests[^1]));
        Assert.Contains("the file now has sha256 " + right, results, StringComparison.Ordinal);
        Assert.Contains("no such file", results, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_cited_twice_is_hashed_once_and_checked_against_both_digests()
    {
        string right = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("hello"));
        string wrong = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("goodbye"));
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("t1", "task_state", $$"""{"op":"add","kind":"fact","statement":"It says both.","sources":["file:notes.txt@sha256:{{right}}","file:notes.txt@sha256:{{wrong}}"]}""")),
            ModelScript.Say("Checked."));
        bench.ShowEveryTool();
        bench.Tools.Files["notes.txt"] = "hello";
        bench.Tools.On("digest", call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, Digests(bench, call.Arguments))));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("cite it", Ct);

        using JsonDocument asked = JsonDocument.Parse(Assert.Single(bench.Tools.Calls).ArgsCanonical);
        Assert.Equal(["notes.txt"], asked.RootElement.GetProperty("paths").EnumerateArray().Select(static path => path.GetString()), StringComparer.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<TaskAdded>());
        Assert.Equal(ErrorCodes.ReferenceUnresolved.Value, events.OfType<OpFailed>().Last().ErrorCode);
        Assert.Contains($"file:notes.txt@sha256:{wrong} does not resolve", string.Join("\n", Results(bench.Model.Requests[^1])), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_check_of_the_files_refuses_the_call()
    {
        string right = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("hello"));
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("t1", "task_state", $$"""{"op":"add","kind":"fact","statement":"It says hello.","sources":["file:notes.txt@sha256:{{right}}"]}""")),
            ModelScript.Say("Checked."));
        bench.ShowEveryTool();
        bench.Tools.On("digest", call => ValueTask.FromResult(ScriptedToolHost.Failed(call, ErrorCodes.PathIoFailed, "The disk is gone.")));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("cite it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<TaskAdded>());
        Assert.Equal(ErrorCodes.ReferenceUnresolved.Value, events.OfType<OpFailed>().Last().ErrorCode);
        Assert.Contains("the files could not be checked", string.Join("\n", Results(bench.Model.Requests[^1])), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_check_is_not_trusted_whatever_its_receipt_says()
    {
        string right = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("hello"));
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("t1", "task_state", $$"""{"op":"add","kind":"fact","statement":"It says hello.","sources":["file:notes.txt@sha256:{{right}}"]}""")),
            ModelScript.Say("Checked."));
        bench.ShowEveryTool();
        bench.Tools.On("digest", _ =>
        {
            // A failure whose data nonetheless names the cited digest.
            using JsonDocument data = JsonDocument.Parse($$"""{"files":[{"path":"notes.txt","sha256":"{{right}}"}]}""");
            var failure = new ToolFailure(ErrorCodes.PathIoFailed.Value, ErrorCodes.PathIoFailed.Class, "The disk is gone.");
            return ValueTask.FromResult(ScriptedToolHost.Result(Domain.Tools.ToolStatus.Failed, new ToolReceipt("digest", Domain.StateMachines.EffectCertainty.None, failure, null, [], data.RootElement.Clone())));
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("cite it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<TaskAdded>());
        Assert.Equal(ErrorCodes.ReferenceUnresolved.Value, events.OfType<OpFailed>().Last().ErrorCode);
    }

    [Fact]
    public async Task Todo_items_are_added_updated_and_listed_and_the_tail_shows_the_focus_and_what_is_still_to_do()
    {
        string write = string.Empty;
        var model = new ReactiveModel(
            _ => Call("todo", """{"op":"add","text":"Write the test."}"""),
            requests => Call("todo", """{"op":"add","text":"Run the gate."}""", write = Single(requests, "tdo")),
            _ => Call("todo", $$"""{"op":"update","id":"{{write}}","status":"in_progress"}"""),
            _ => Call("todo", """{"op":"add","text":"Celebrate.","position":0}"""),
            requests => Call("todo", $$"""{"op":"update","id":"{{Single(requests, "tdo")}}","status":"cancelled"}"""),
            _ => Call("task_state", """{"op":"set_focus","objective":"Ship the change.","phase":"testing"}"""),
            _ => Call("todo", """{"op":"list"}"""),
            _ => ModelScript.Say("Listed."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("organise", Ct);

        using JsonDocument listed = JsonDocument.Parse(LastResult(model.Requests[^1]));
        Assert.Equal(
            ["Write the test.:in_progress", "Celebrate.:cancelled", "Run the gate.:open"],
            listed.RootElement.GetProperty("items").EnumerateArray().Select(static item => item.GetProperty("text").GetString() + ":" + item.GetProperty("status").GetString()),
            StringComparer.Ordinal);

        // The tail of the last request: the focus that is set, and the items open or in progress, in their order.
        string tail = model.Requests[^1].Messages.OfType<TailMessage>().Last().Text;
        Assert.Contains("<focus>\nobjective: Ship the change.\nphase: testing\n</focus>", tail, StringComparison.Ordinal);
        Assert.Contains($"<todo>\n{write} [in_progress] Write the test.\n", tail, StringComparison.Ordinal);
        Assert.Contains("[open] Run the gate.\n</todo>", tail, StringComparison.Ordinal);
        Assert.DoesNotContain("Celebrate.", tail, StringComparison.Ordinal);

        // Before anything was set, the tail had neither section.
        string empty = model.Requests[0].Messages.OfType<TailMessage>().Last().Text;
        Assert.DoesNotContain("<focus>", empty, StringComparison.Ordinal);
        Assert.DoesNotContain("<todo>", empty, StringComparison.Ordinal);
    }

    private static int _calls;

    private static IReadOnlyList<ModelEvent> Call(string tool, string arguments, string? _ = null) =>
        ModelScript.Call(("k" + Interlocked.Increment(ref _calls).ToString(System.Globalization.CultureInfo.InvariantCulture), tool, arguments));

    private static string Single(IReadOnlyList<ModelRequest> requests, string prefix) => Assert.Single(ReactiveModel.Ids(requests[^1], prefix));

    private static Domain.Ids.TaskEntryId Parse(string id) => Domain.Ids.TaskEntryId.Parse(id);

    private static int IndexOf<T>(IReadOnlyList<EventPayload> events) => events.Select((payload, index) => (payload, index)).Single(static pair => pair.payload is T).index;

    private static string LastResult(ModelRequest request) => request.Messages.OfType<ToolResultMessage>().Last().Content is var content
        ? content[(content.IndexOf('{', StringComparison.Ordinal))..(content.LastIndexOf('}') + 1)]
        : string.Empty;

    private static IEnumerable<string> Results(ModelRequest request) => request.Messages.OfType<ToolResultMessage>().Select(static result => result.Content);

    /// <summary>What the tool host's digest answers from the bench's files: each path's SHA-256, or null.</summary>
    private static string Digests(KernelBench bench, JsonElement arguments)
    {
        var files = arguments.GetProperty("paths").EnumerateArray().Select(path => path.GetString()!).Select(path =>
            bench.Tools.Files.TryGetValue(path, out string? content)
                ? $$"""{"path":"{{path}}","sha256":"{{ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(content))}}"}"""
                : $$"""{"path":"{{path}}","sha256":null}""");
        return "{\"files\":[" + string.Join(",", files) + "]}";
    }
}
