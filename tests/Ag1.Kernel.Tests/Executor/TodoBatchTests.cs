using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The to-do tool after D-P8-65 (the owner's step list of 2026-12-04): a list of items in one call, one item at a time as before, an
/// item added with a status that takes it in the same batch, an item set in progress that moves the one that was back to open, an update
/// that changes nothing that succeeds and writes nothing, and refusals that say what to send instead. The journal still checks every event.
/// </summary>
public sealed class TodoBatchTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Several_items_are_added_in_one_call_each_with_its_status_and_one_in_progress_at_most()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("t1", "todo", """{"op":"add","items":[{"text":"Lay out the page.","status":"done"},{"text":"Write the game loop.","status":"in_progress"},{"text":"Add sound.","status":"in_progress"},{"text":"Test it."}]}""")),
            ModelScript.Say("Planned."));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("plan a game", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<OpSucceeded>());
        Assert.Empty(events.OfType<OpFailed>());
        Assert.Equal(["Lay out the page.", "Write the game loop.", "Add sound.", "Test it."], events.OfType<TodoAdded>().OrderBy(static added => added.Position).Select(static added => added.Text), StringComparer.Ordinal);

        // The list as the batch left it: the done one done, the later of the two in progress, the other moved back to open.
        using JsonDocument result = JsonDocument.Parse(LastResult(bench.Model.Requests[^1]));
        Dictionary<string, string> statuses = result.RootElement.GetProperty("items").EnumerateArray()
            .ToDictionary(static item => item.GetProperty("text").GetString()!, static item => item.GetProperty("status").GetString()!, StringComparer.Ordinal);
        Assert.Equal(("done", "open", "in_progress", "open"), (statuses["Lay out the page."], statuses["Write the game loop."], statuses["Add sound."], statuses["Test it."]));
        string tail = bench.Model.Requests[^1].Messages.OfType<TailMessage>().Last().Text;
        Assert.Contains("[in_progress] Add sound.", tail, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(tail, @"\[in_progress\]", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
    }

    /// <summary>The first call most runs of a local Qwen made (2026-12-10): a batch whose items are "pending", taken as open.</summary>
    [Fact]
    public async Task A_batch_of_pending_items_is_added_open_and_another_word_for_a_status_is_taken()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("t1", "todo", """{"op":"add","items":[{"text":"Read the brief.","status":"pending"},{"text":"Build it.","status":"in progress"},{"text":"Test it.","status":"Pending"}]}""")),
            ModelScript.Say("Planned."));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("plan", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<OpSucceeded>());
        Assert.Equal(3, events.OfType<TodoAdded>().Count());
        Assert.Equal(TodoStatus.InProgress, Assert.Single(events.OfType<TodoUpdated>()).Status);
        using JsonDocument result = JsonDocument.Parse(LastResult(bench.Model.Requests[^1]));
        Assert.Equal(["open", "in_progress", "open"], result.RootElement.GetProperty("items").EnumerateArray().Select(static item => item.GetProperty("status").GetString()!), StringComparer.Ordinal);
    }

    [Fact]
    public async Task One_item_at_a_time_still_works_and_an_add_with_a_status_takes_it()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("t1", "todo", """{"op":"add","text":"Read the brief.","status":"in_progress"}""")),
            ModelScript.Say("Started."));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("start", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        TodoAdded added = Assert.Single(events.OfType<TodoAdded>());
        Assert.Equal(new TodoUpdated(added.ItemId, Status: TodoStatus.InProgress), Assert.Single(events.OfType<TodoUpdated>()));
        using JsonDocument result = JsonDocument.Parse(LastResult(bench.Model.Requests[^1]));
        Assert.Equal("in_progress", result.RootElement.GetProperty("item").GetProperty("status").GetString());
        JsonElement active = Assert.Single(result.RootElement.GetProperty("active").EnumerateArray());
        Assert.Equal("t1", active.GetProperty("id").GetString());
        Assert.Equal("Read the brief.", active.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Several_items_are_updated_in_one_call_and_an_update_that_changes_nothing_succeeds_and_writes_nothing()
    {
        string first = string.Empty;
        string second = string.Empty;
        var model = new ReactiveModel(
            _ => Call("""{"op":"add","items":[{"text":"One."},{"text":"Two."}]}"""),
            requests =>
            {
                (first, second) = Ids(requests);
                return Call($$"""{"op":"update","items":[{"id":"{{first}}","status":"done"},{"id":"{{second}}","status":"in_progress"}]}""");
            },
            _ => Call($$"""{"op":"update","id":"{{first}}","status":"done"}"""),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(3, events.OfType<OpSucceeded>().Count());
        Assert.Empty(events.OfType<OpFailed>());

        // Two updates from the batch; the repeated "done" of a done item writes nothing.
        Assert.Equal(
            [("t1", TodoStatus.Done), ("t2", TodoStatus.InProgress)],
            events.OfType<TodoUpdated>().Select(updated => (Short(events, updated.ItemId), updated.Status!.Value)));
        Assert.Equal(("t1", "t2"), (first, second));
    }

    [Fact]
    public async Task An_exact_unique_title_recovers_an_update_without_guessing_an_immutable_id()
    {
        var model = new ReactiveModel(
            _ => Call("""{"op":"add","items":[{"text":"Inspect output."},{"text":"Run tests."}]}"""),
            _ => Call("""{"op":"update","match_text":"Run tests.","status":"in_progress"}"""),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work", Ct);

        TodoUpdated updated = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TodoUpdated>());
        Assert.Equal(TodoStatus.InProgress, updated.Status);
        string receipt = LastResult(model.Requests[^1]);
        Assert.Contains("\"active\"", receipt, StringComparison.Ordinal);
        Assert.Contains("\"update_selector\"", receipt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_agreeing_id_and_exact_title_are_accepted_but_a_conflicting_pair_fails_closed()
    {
        string id = string.Empty;
        var model = new ReactiveModel(
            _ => Call("""{"op":"add","items":[{"text":"First task."},{"text":"Second task."}]}"""),
            requests =>
            {
                (id, _) = Ids(requests);
                return Call($$"""{"op":"update","id":"{{id}}","match_text":"First task.","status":"in_progress"}""");
            },
            _ => Call($$"""{"op":"update","id":"{{id}}","match_text":"Second task.","status":"done"}"""),
            _ => ModelScript.Say("Stopped."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(ErrorCodes.PreconditionViolated.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        TodoUpdated update = Assert.Single(events.OfType<TodoUpdated>());
        Assert.Equal((id, TodoStatus.InProgress), (Short(events, update.ItemId), update.Status!.Value));
        Assert.Contains("does not exactly match match_text", string.Join("\n", Results(model.Requests[^1])), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bad_id_returns_the_live_copy_safe_choices()
    {
        var model = new ReactiveModel(
            _ => Call("""{"op":"add","text":"Keep this task."}"""),
            _ => Call("""{"op":"update","id":"tdo_0000000000000000000000000000beef","status":"done"}"""),
            _ => ModelScript.Say("Stopped."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work", Ct);

        string result = string.Join("\n", Results(model.Requests[^1]));
        Assert.Contains("The list has no item tdo_0000000000000000000000000000beef. The open to-dos: t1 [open] Keep this task.", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_later_bad_selector_rejects_the_entire_update_batch_without_partially_mutating_earlier_items()
    {
        string first = string.Empty;
        var model = new ReactiveModel(
            _ => Call("""{"op":"add","items":[{"text":"First task."},{"text":"Second task."}]}"""),
            requests =>
            {
                (first, _) = Ids(requests);
                return Call($$"""{"op":"update","items":[{"id":"{{first}}","status":"done"},{"id":"tdo_bad","status":"in_progress"}]}""");
            },
            _ => ModelScript.Say("Stopped."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Assert.Empty(events.OfType<TodoUpdated>());
        string result = string.Join("\n", Results(model.Requests[^1]));
        Assert.Contains("First task.", result, StringComparison.Ordinal);
        Assert.Contains("Second task.", result, StringComparison.Ordinal);
        Assert.NotEmpty(first);
    }

    [Fact]
    public async Task Exact_title_selectors_work_in_a_batch_but_a_duplicate_target_fails_before_any_write()
    {
        string first = string.Empty;
        var model = new ReactiveModel(
            _ => Call("""{"op":"add","items":[{"text":"First task."},{"text":"Second task."}]}"""),
            _ => Call("""{"op":"update","items":[{"match_text":"First task.","status":"done"},{"match_text":"Second task.","status":"in_progress"}]}"""),
            requests =>
            {
                (first, _) = Ids(requests);
                return Call($$"""{"op":"update","items":[{"id":"{{first}}","status":"done"},{"id":"{{first}}","status":"done"}]}""");
            },
            _ => ModelScript.Say("Stopped."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(ErrorCodes.PreconditionViolated.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Dictionary<string, string> names = events.OfType<TodoAdded>().ToDictionary(static added => added.ItemId.ToString(), static added => added.Text, StringComparer.Ordinal);
        Assert.Equal(
            [("First task.", TodoStatus.Done), ("Second task.", TodoStatus.InProgress)],
            events.OfType<TodoUpdated>().Select(updated => (names[updated.ItemId.ToString()], updated.Status!.Value)));
        string result = string.Join("\n", Results(model.Requests[^1]));
        Assert.Contains("more than once", result, StringComparison.Ordinal);
        Assert.Contains("Second task.", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_ambiguous_exact_title_fails_closed_without_updating_either_item()
    {
        var model = new ReactiveModel(
            _ => Call("""{"op":"add","items":[{"text":"Review the output."},{"text":"Review the output."}]}"""),
            _ => Call("""{"op":"update","match_text":"Review the output.","status":"done"}"""),
            _ => ModelScript.Say("Blocked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(ErrorCodes.PreconditionViolated.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Assert.Empty(events.OfType<TodoUpdated>());
        string result = string.Join("\n", Results(model.Requests[^1]));
        Assert.Contains("More than one to-do has the exact title 'Review the output.'. Use one id; matching choices: t1 [open] Review the output., t2 [open] Review the output.", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"op":"update","id":"tdo_0000000000000000000000000000beef","status":"done"}""", "AG1-JRN-016", "The list has no item tdo_0000000000000000000000000000beef. There are no open or in-progress to-dos.")]
    [InlineData("""{"op":"update","id":"t7","status":"done"}""", "AG1-JRN-016", "The list has no item t7. There are no open or in-progress to-dos.")]
    [InlineData("""{"op":"update","id":"#7","status":"done"}""", "AG1-JRN-016", "The list has no item t7.")]
    [InlineData("""{"op":"update","id":"beef","status":"done"}""", "AG1-TOL-002", "'beef' is not a to-do id: ids look like t1.")]
    [InlineData("""{"op":"update","id":"t0","status":"done"}""", "AG1-TOL-002", "'t0' is not a to-do id: ids look like t1.")]
    public async Task An_id_the_list_does_not_have_is_refused_with_where_to_find_the_ids(string arguments, string code, string advice)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("t1", "todo", arguments)), ModelScript.Say("Fine."));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("update", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(code, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Assert.Contains(advice, string.Join("\n", Results(bench.Model.Requests[^1])), StringComparison.Ordinal);
    }

    /// <summary>
    /// An id the list has not got and a change its rules refuse are the model's ordinary mistakes, told as such (2026-12-10): not as a
    /// Bug, the class their journal codes keep for the harness's own events.
    /// </summary>
    [Fact]
    public async Task An_unknown_id_and_a_refused_change_are_told_as_validation_and_conflict_not_as_a_bug()
    {
        var model = new ReactiveModel(
            _ => Call("""{"op":"add","text":"Finish.","status":"done"}"""),
            _ => Call("""{"op":"update","id":"t9","status":"done"}"""),
            _ => Call("""{"op":"update","id":"t1","text":"Finish again."}"""),
            _ => ModelScript.Say("Stopped."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("try", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal([ErrorCodes.EntityNotFound.Value, ErrorCodes.PreconditionViolated.Value], events.OfType<OpFailed>().Select(static failed => failed.ErrorCode), StringComparer.Ordinal);
        string results = string.Join("\n", Results(model.Requests[^1]));
        Assert.Contains("error: Validation (AG1-JRN-016): The list has no item t9.", results, StringComparison.Ordinal);
        Assert.Contains("error: Conflict (AG1-JRN-017): Item t1 is done, and a done or cancelled item stays so", results, StringComparison.Ordinal);
        Assert.DoesNotContain("Bug", results, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_done_item_changed_and_a_list_that_would_overflow_are_refused_with_what_to_send_instead_and_nothing_is_written()
    {
        string done = string.Empty;
        string many = "[" + string.Join(",", Enumerable.Range(1, 50).Select(static n => "{\"text\":\"Item " + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".\"}")) + "]";
        var model = new ReactiveModel(
            _ => Call("""{"op":"add","text":"Finish.","status":"done"}"""),
            requests => Call($$"""{"op":"update","id":"{{done = Assert.Single(ReactiveModel.Ids(requests[^1], "tdo"))}}","text":"Finish again."}"""),
            _ => Call("""{"op":"add","text":"Open one."}"""),
            _ => Call($$"""{"op":"add","items":{{many}}}"""),
            _ => ModelScript.Say("Stopped."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("try", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal([ErrorCodes.PreconditionViolated.Value, ErrorCodes.ProjectionCapacity.Value], events.OfType<OpFailed>().Select(static failed => failed.ErrorCode), StringComparer.Ordinal);
        Assert.Equal(2, events.OfType<TodoAdded>().Count());
        string results = string.Join("\n", Results(model.Requests[^1]));
        Assert.Contains("add a new item (op add) for the work that remains", results, StringComparison.Ordinal);
        Assert.Contains("so 49 more fit: mark finished items done or cancelled (op update) first, or add fewer", results, StringComparison.Ordinal);
        Assert.NotEmpty(done);
    }

    private static int _calls;

    private static IReadOnlyList<ModelEvent> Call(string arguments) =>
        ModelScript.Call(("b" + Interlocked.Increment(ref _calls).ToString(System.Globalization.CultureInfo.InvariantCulture), "todo", arguments));

    private static (string First, string Second) Ids(IReadOnlyList<ModelRequest> requests)
    {
        IReadOnlyList<string> ids = [.. ReactiveModel.Ids(requests[^1], "tdo")];
        Assert.Equal(2, ids.Count);
        return (ids[0], ids[1]);
    }

    /// <summary>The short id the model is shown for <paramref name="id"/>: its place among the items created, from 1.</summary>
    private static string Short(IReadOnlyList<EventPayload> events, Ag1.Domain.Ids.TodoItemId id) =>
        "t" + (events.OfType<TodoAdded>().Select(static added => added.ItemId).ToList().IndexOf(id) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string LastResult(ModelRequest request) => request.Messages.OfType<ToolResultMessage>().Last().Content is var content
        ? content[content.IndexOf('{', StringComparison.Ordinal)..(content.LastIndexOf('}') + 1)]
        : string.Empty;

    private static IEnumerable<string> Results(ModelRequest request) => request.Messages.OfType<ToolResultMessage>().Select(static result => result.Content);
}
