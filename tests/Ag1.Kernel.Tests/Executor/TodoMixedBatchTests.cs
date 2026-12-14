using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// A to-do batch that mixes new items and changes (dev run of 2026-12-10: refused three times in 120 calls). Each item of items is
/// taken by its own shape, under op add and op update alike: an id or exact match_text changes that item, text with neither adds one.
/// The items are applied in the order given, as one call, all or nothing; the events are the journal's usual TodoAdded and TodoUpdated.
/// </summary>
public sealed class TodoMixedBatchTests
{
    private const string TwoOpen = """{"op":"add","items":[{"text":"Write the parser."},{"text":"Write the tests."}]}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_update_batch_with_a_new_item_changes_and_adds_in_the_order_given_and_says_so()
    {
        (IReadOnlyList<EventPayload> events, string result, _) = await RunAsync(
            """{"op":"update","items":[{"id":"t1","status":"done"},{"text":"Fix the code span.","status":"done"},{"id":"t2","status":"in_progress"}]}""");

        TodoAdded[] added = [.. events.OfType<TodoAdded>()];
        Assert.Equal(3, added.Length);
        EventPayload[] batch = [.. events.SkipWhile(payload => !ReferenceEquals(payload, added[1])).Skip(1).Where(static payload => payload is TodoAdded or TodoUpdated)];
        Assert.Equal(
            [
                new TodoUpdated(added[0].ItemId, Status: TodoStatus.Done),
                added[2],
                new TodoUpdated(added[2].ItemId, Status: TodoStatus.Done),
                new TodoUpdated(added[1].ItemId, Status: TodoStatus.InProgress),
            ],
            batch);
        Assert.Equal("Fix the code span.", added[2].Text);
        Assert.Equal(2, added[2].Position);

        using JsonDocument receipt = JsonDocument.Parse(result);
        Assert.Equal("2 changed, 1 added, in the order given", receipt.RootElement.GetProperty("done").GetString());
    }

    [Fact]
    public async Task An_add_batch_whose_first_items_name_ids_changes_them_and_adds_the_rest()
    {
        (IReadOnlyList<EventPayload> events, string result, _) = await RunAsync(
            """{"op":"add","items":[{"id":"t1","status":"done"},{"id":"t2","status":"in_progress"},{"text":"Audit escape.mjs."}]}""");

        TodoAdded[] added = [.. events.OfType<TodoAdded>()];
        Assert.Equal("Audit escape.mjs.", added[^1].Text);
        Assert.Equal(new TodoUpdated(added[0].ItemId, Status: TodoStatus.Done), events.OfType<TodoUpdated>().First());
        Assert.Equal(new TodoUpdated(added[1].ItemId, Status: TodoStatus.InProgress), events.OfType<TodoUpdated>().Last());
        Assert.Equal("2 changed, 1 added, in the order given", JsonDocument.Parse(result).RootElement.GetProperty("done").GetString());
    }

    [Fact]
    public async Task A_new_item_with_an_id_the_list_has_not_got_is_refused_with_what_to_send_and_nothing_is_written()
    {
        (IReadOnlyList<EventPayload> events, _, string results) = await RunAsync(
            """{"op":"add","items":[{"id":"d1","text":"Fix escapeHtml.","status":"done"},{"text":"Fix the slugger."}]}""");

        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Assert.Equal(2, events.OfType<TodoAdded>().Count());
        Assert.Contains("'d1' is not a to-do id: ids look like t1. To add it as a new item, send it without id: the list gives each new item its id.", results, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_match_text_that_is_an_id_is_refused_with_what_it_is_and_the_items_before_it_are_not_changed()
    {
        (IReadOnlyList<EventPayload> events, _, string results) = await RunAsync(
            """{"op":"add","items":[{"id":"t1","status":"done"},{"id":"t2","status":"in_progress"},{"text":"Audit escape.mjs.","match_text":"t2"}]}""");

        Assert.Equal(ErrorCodes.EntityNotFound.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Assert.Equal(2, events.OfType<TodoAdded>().Count());
        Assert.Empty(events.OfType<TodoUpdated>());
        Assert.Contains("No to-do has the exact title 't2'. 't2' is an id, not a title: send it as id to change that item, or leave match_text out to add a new item.", results, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_mixed_batch_refused_at_a_later_item_adds_and_changes_nothing()
    {
        (IReadOnlyList<EventPayload> events, _, string results) = await RunAsync(
            """{"op":"update","items":[{"text":"New work."},{"id":"t1","status":"done"},{"id":"t9","status":"done"}]}""");

        Assert.Single(events.OfType<OpFailed>());
        Assert.Equal(2, events.OfType<TodoAdded>().Count());
        Assert.Empty(events.OfType<TodoUpdated>());
        Assert.Contains("The list has no item t9.", results, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_batch_of_one_kind_under_its_own_op_records_and_answers_as_before()
    {
        (IReadOnlyList<EventPayload> events, string result, _) = await RunAsync("""{"op":"update","items":[{"id":"t1","status":"done"}]}""");

        Assert.Equal(new TodoUpdated(events.OfType<TodoAdded>().First().ItemId, Status: TodoStatus.Done), Assert.Single(events.OfType<TodoUpdated>()));
        Assert.False(JsonDocument.Parse(result).RootElement.TryGetProperty("done", out _));
    }

    [Fact]
    public async Task A_title_copied_from_the_tail_where_its_angle_brackets_are_entities_selects_its_item()
    {
        // The trial of candidate fe09a90 (2026-12-11): the tail shows a title's < and > as entities, so that no text opens a section of
        // it, and the todo tool's answers show the title as it is; the model copied the tail's form into match_text and was refused.
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "todo", """{"op":"add","items":[{"text":"Print PASS <n> tests & exit 0"},{"text":"Write the tests."}]}""")),
            _ => ModelScript.Call(("c2", "todo", """{"op":"update","match_text":"Print PASS &lt;n&gt; tests &amp; exit 0","status":"done"}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work", Ct);

        string tail = model.Requests[1].Messages.OfType<TailMessage>().Last().Text;
        Assert.Contains("t1 [open] Print PASS &lt;n&gt; tests &amp; exit 0", tail, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<OpFailed>());
        Assert.Equal(new TodoUpdated(events.OfType<TodoAdded>().First().ItemId, Status: TodoStatus.Done), Assert.Single(events.OfType<TodoUpdated>()));
    }

    [Fact]
    public async Task A_steps_title_copied_whole_or_cut_elsewhere_selects_its_cut_item_and_the_index_cuts_where_the_title_does()
    {
        // The model check of 57d39aa (2026-12-11): a step's to-do title was cut at 120 characters and the draft index at 140, so a title
        // copied from one did not match the other. Both cut at one length now, and a title cut at another length, or the step whole, is
        // taken for its item when no title is the text exactly.
        string whole = "Build the city's road grid with " + new string('r', 150) + " and its crossings";
        var step = new PlanStep("S1", whole, [], [], null, null, null, [], [], null);
        string title = PlanProgress.ItemText(step);
        Assert.Equal(whole[..PlanProgress.MaxItemText] + "…", title[4..]);
        Assert.Contains(whole[..PlanProgress.MaxItemText] + "…", PlanTail.Index(step), StringComparison.Ordinal);

        string items = $$"""{"op":"add","items":[{"text":"{{title}}"},{"text":"S2: Write the tests."}]}""";
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "todo", items)),
            _ => ModelScript.Call(("c2", "todo", $$"""{"op":"update","match_text":"S1: {{whole}}","status":"in_progress"}""")),
            _ => ModelScript.Call(("c3", "todo", $$"""{"op":"update","match_text":"S1: {{whole[..100]}}…","status":"done"}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<OpFailed>());
        Ag1.Domain.Ids.TodoItemId first = events.OfType<TodoAdded>().First().ItemId;
        Assert.Equal([TodoStatus.InProgress, TodoStatus.Done], events.OfType<TodoUpdated>().Where(updated => updated.ItemId == first).Select(static updated => updated.Status));
    }

    /// <summary>Adds two open items, t1 and t2, then makes <paramref name="call"/>: the session's events, the last result's JSON and every result.</summary>
    private static async Task<(IReadOnlyList<EventPayload> Events, string Result, string Results)> RunAsync(string call)
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "todo", TwoOpen)),
            _ => ModelScript.Call(("c2", "todo", call)),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work", Ct);

        string last = model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content;
        int start = last.IndexOf('{', StringComparison.Ordinal);
        string json = start < 0 ? string.Empty : last[start..(last.LastIndexOf('}') + 1)];
        return (await bench.EventsAsync(session.SessionId), json, string.Join("\n", model.Requests[^1].Messages.OfType<ToolResultMessage>().Select(static result => result.Content)));
    }
}
