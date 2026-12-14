using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context.Compaction;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// Short to-do ids (2026-12-10): the model is shown <c>t1</c>, <c>t2</c>, ... by the order the session created its items, never one used
/// twice, derived from the journal's events and so the same after a restart; it may name an item <c>t7</c>, <c>#7</c>, <c>7</c> or by the
/// journal's <c>tdo_...</c>; and a summary names an open item by its short id.
/// </summary>
public sealed class TodoShortIdTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Items_are_numbered_in_the_order_they_were_made_across_batches_and_a_closed_item_keeps_its_number()
    {
        var model = new ReactiveModel(
            _ => Call("""{"op":"add","items":[{"text":"One."},{"text":"Two."}]}"""),
            _ => Call("""{"op":"update","items":[{"id":"t1","status":"done"},{"id":"t2","status":"cancelled"}]}"""),
            _ => Call("""{"op":"add","items":[{"text":"Three."},{"text":"Four."}]}"""),
            _ => Call("""{"op":"update","id":"#3","status":"in_progress"}"""),
            _ => Call("""{"op":"update","id":"4","text":"Four, again."}"""),
            _ => Call("""{"op":"list"}"""),
            _ => ModelScript.Say("Listed."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("work", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<OpFailed>());
        Assert.Equal(
            ["t1:One.:done", "t2:Two.:cancelled", "t3:Three.:in_progress", "t4:Four, again.:open"],
            Listed(model.Requests[^1]),
            StringComparer.Ordinal);
        string tail = model.Requests[^1].Messages.OfType<TailMessage>().Last().Text;
        Assert.Contains("<todo>\ndone 1 of 3\nt3 [in_progress] Three.\nt4 [open] Four, again.\n</todo>", tail, StringComparison.Ordinal);
        Assert.DoesNotContain("tdo_", tail, StringComparison.Ordinal);
        Assert.DoesNotContain("tdo_", string.Join("\n", model.Requests[^1].Messages.OfType<ToolResultMessage>().Select(static result => result.Content)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_numbers_are_the_same_after_a_restart_and_the_next_item_takes_the_next_number()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("a1", "todo", """{"op":"add","items":[{"text":"One.","status":"done"},{"text":"Two."},{"text":"Three.","status":"cancelled"}]}""")),
            ModelScript.Say("Planned."));
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("plan", Ct);
        TodoItemId two = (await bench.EventsAsync(session.SessionId)).OfType<TodoAdded>().Single(static added => string.Equals(added.Text, "Two.", StringComparison.Ordinal)).ItemId;

        await bench.CrashAndRestartAsync();
        var model = new ReactiveModel(
            _ => Call("""{"op":"add","text":"Four."}"""),
            _ => Call($$"""{"op":"update","id":"{{two}}","status":"in_progress"}"""),
            _ => Call("""{"op":"list"}"""),
            _ => ModelScript.Say("Listed."));
        bench.ModelOverride = model;
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("go on", Ct);

        // Items added done or cancelled are made first in their batch, so One. and Three. are t1 and t2, and Two. is t3.
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<OpFailed>());
        Assert.Equal(
            ["t1:One.:done", "t3:Two.:in_progress", "t2:Three.:cancelled", "t4:Four.:open"],
            Listed(model.Requests[^1]),
            StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("t2")]
    [InlineData("T2")]
    [InlineData("#2")]
    [InlineData("2")]
    [InlineData(" t2 ")]
    public void Every_spelling_of_a_short_id_names_the_same_number(string given) => Assert.Equal(2, TodoNumbers.Number(given));

    [Theory]
    [InlineData("t0")]
    [InlineData("t")]
    [InlineData("#")]
    [InlineData("t-1")]
    [InlineData("t1.5")]
    [InlineData("tt1")]
    [InlineData("1234567890")]
    [InlineData("tdo_00000000000000000000000000000001")]
    public void Anything_else_is_no_short_id(string given) => Assert.Null(TodoNumbers.Number(given));

    [Fact]
    public void Another_session_numbers_its_own_list_from_one()
    {
        var ids = new SequentialIdSource();
        var first = new CognitionRecord();
        var second = new CognitionRecord();
        first.Apply(new TodoAdded(TodoItemId.New(ids), "a", 0));
        first.Apply(new TodoAdded(TodoItemId.New(ids), "b", 1));
        second.Apply(new TodoAdded(TodoItemId.New(ids), "c", 0));

        Assert.Equal(["t1", "t2"], first.Todos.Select(TodoNumbers.Short), StringComparer.Ordinal);
        Assert.Equal("t1", TodoNumbers.Short(Assert.Single(second.Todos)));
    }

    [Theory]
    [InlineData("t2")]
    [InlineData("#2")]
    [InlineData("2")]
    [InlineData("tdo_00000000000000000000000000000002")]
    public void A_summary_names_an_open_item_by_its_short_id_in_any_spelling_or_by_its_long_id(string named)
    {
        var record = new SessionRecord(new Domain.Ids.SessionId(1));
        record.Apply(new TodoAdded(TodoItemId.Parse("tdo_00000000000000000000000000000001"), "Done already.", 0));
        record.Apply(new TodoUpdated(TodoItemId.Parse("tdo_00000000000000000000000000000001"), Status: TodoStatus.Done));
        record.Apply(new TodoAdded(TodoItemId.Parse("tdo_00000000000000000000000000000002"), "Still to do.", 1));
        IReadOnlyList<string> required = SummaryChecks.Required(record);
        Assert.Equal(["t2"], required, StringComparer.Ordinal);

        using JsonDocument summary = JsonDocument.Parse($$"""{"objective":"o","openItems":["{{named}}"],"evidenceRefs":[]}""");
        Assert.Empty(SummaryChecks.Problems(summary.RootElement, required, "prompt", "tail", SummaryChecks.Aliases(record)));
        using JsonDocument other = JsonDocument.Parse("""{"objective":"o","openItems":["t1"],"evidenceRefs":[]}""");
        Assert.Equal(
            "these open items are named neither in openItems nor in evidenceRefs: t2",
            Assert.Single(SummaryChecks.Problems(other.RootElement, required, "prompt", "tail", SummaryChecks.Aliases(record))));
    }

    private static int _calls;

    private static IReadOnlyList<ModelEvent> Call(string arguments) =>
        ModelScript.Call(("s" + Interlocked.Increment(ref _calls).ToString(System.Globalization.CultureInfo.InvariantCulture), "todo", arguments));

    /// <summary>The items of the request's last tool result, a list: id, text and status of each.</summary>
    private static IReadOnlyList<string> Listed(ModelRequest request)
    {
        string content = request.Messages.OfType<ToolResultMessage>().Last().Content;
        using JsonDocument listed = JsonDocument.Parse(content[content.IndexOf('{', StringComparison.Ordinal)..(content.LastIndexOf('}') + 1)]);
        return [.. listed.RootElement.GetProperty("items").EnumerateArray()
            .Select(static item => item.GetProperty("id").GetString() + ":" + item.GetProperty("text").GetString() + ":" + item.GetProperty("status").GetString())];
    }
}
