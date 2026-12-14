using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Tools.Catalog;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// The arguments of the Kernel tools of P4 step 2 (plan revision 36, K3): one closed object whose <c>op</c> picks
/// what the call does, with exactly the members that op takes; a call that breaks that is refused before any
/// operation exists, with <c>ToolArgumentsInvalid</c>.
/// </summary>
public sealed class KernelToolArgumentTests
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();

    [Theory]
    [InlineData("""{"op":"add","kind":"fact","statement":"It builds.","sources":["verify:vrf_00000000000000000000000000000001"],"confidence":"high","reason":"The receipt."}""")]
    [InlineData("""{"op":"update","id":"ent_00000000000000000000000000000001","statement":"It still builds."}""")]
    [InlineData("""{"op":"resolve","id":"ent_00000000000000000000000000000001"}""")]
    [InlineData("""{"op":"supersede","id":"ent_00000000000000000000000000000001","by":"ent_00000000000000000000000000000002"}""")]
    [InlineData("""{"op":"set_focus","objective":"Ship it.","next_action":"Run the gate.","blocker_id":"ent_00000000000000000000000000000003"}""")]
    [InlineData("""{"op":"set_focus"}""")]
    [InlineData("""{"op":"get"}""")]
    public void Every_op_of_task_state_with_its_members_is_accepted(string arguments) =>
        Assert.True(Catalog.TryPrepare("task_state", Json(arguments), out _, out _));

    [Theory]
    [InlineData("""{"op":"add","kind":"fact"}""", "$/statement: op add needs it")]
    [InlineData("""{"op":"add","statement":"No kind."}""", "$/kind: op add needs it")]
    [InlineData("""{"op":"add","kind":"fact","statement":"x","id":"ent_00000000000000000000000000000001"}""", "$/id: op add takes only")]
    [InlineData("""{"op":"update","id":"ent_00000000000000000000000000000001"}""", "op update changes at least one of statement, confidence, reason, sources")]
    [InlineData("""{"op":"update","statement":"No id."}""", "$/id: op update needs it")]
    [InlineData("""{"op":"update","id":"ent_00000000000000000000000000000001","kind":"fact"}""", "$/kind: op update takes only")]
    [InlineData("""{"op":"resolve"}""", "$/id: op resolve needs it")]
    [InlineData("""{"op":"resolve","id":"ent_00000000000000000000000000000001","statement":"x"}""", "$/statement: op resolve takes only")]
    [InlineData("""{"op":"supersede","id":"ent_00000000000000000000000000000001"}""", "$/by: op supersede needs it")]
    [InlineData("""{"op":"set_focus","statement":"x"}""", "$/statement: op set_focus takes only")]
    [InlineData("""{"op":"get","id":"ent_00000000000000000000000000000001"}""", "$/id: op get takes only")]
    public void A_task_state_call_with_a_member_its_op_does_not_take_or_lacks_is_refused(string arguments, string problem) =>
        Refused("task_state", arguments, problem);

    [Theory]
    [InlineData("""{"op":"add","kind":"guess","statement":"x"}""")]
    [InlineData("""{"op":"add","kind":"fact","statement":""}""")]
    [InlineData("""{"op":"add","kind":"fact","confidence":"certain","statement":"x"}""")]
    [InlineData("""{"op":"add","kind":"fact","statement":"x","sources":["a","b","c","d","e","f","g","h","i","j","k"]}""")]
    [InlineData("""{"op":"delete"}""")]
    [InlineData("""{"kind":"fact","statement":"x"}""")]
    public void A_task_state_call_its_schema_refuses_is_refused(string arguments) =>
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("task_state", arguments).Code);

    [Fact]
    public void A_task_state_statement_is_at_most_600_units()
    {
        Assert.True(Catalog.TryPrepare("task_state", Json($$"""{"op":"add","kind":"decision","statement":"{{new string('s', 600)}}"}"""), out _, out _));
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("task_state", $$"""{"op":"add","kind":"decision","statement":"{{new string('s', 601)}}"}""").Code);
    }

    [Theory]
    [InlineData("""{"op":"add","text":"Write the test."}""")]
    [InlineData("""{"op":"add","text":"Write the test.","position":3}""")]
    [InlineData("""{"op":"update","id":"tdo_00000000000000000000000000000001","status":"done"}""")]
    [InlineData("""{"op":"update","match_text":"Write the test.","status":"done"}""")]
    [InlineData("""{"op":"update","id":"tdo_00000000000000000000000000000001","match_text":"Write the test.","status":"done"}""")]
    [InlineData("""{"op":"list"}""")]

    // Lenient since D-P8-65: an add carries a status, several items come in one call, an update with nothing to change is a no-op,
    // and a member add or update does not use is ignored.
    [InlineData("""{"op":"add","text":"x","status":"done"}""")]
    [InlineData("""{"op":"add","items":[{"text":"a"},{"text":"b","status":"in_progress"}]}""")]
    [InlineData("""{"op":"update","items":[{"id":"tdo_00000000000000000000000000000001","status":"done"},{"id":"tdo_00000000000000000000000000000002","text":"c"}]}""")]
    [InlineData("""{"op":"update","items":[{"match_text":"First task.","status":"done"},{"match_text":"Second task.","status":"done"}]}""")]
    [InlineData("""{"op":"update","id":"tdo_00000000000000000000000000000001"}""")]

    // Each item of items is taken by its own shape (2026-12-10): an id or match_text changes an item, text alone adds one.
    [InlineData("""{"op":"add","items":[{"id":"t2","status":"done"},{"text":"New."},{"match_text":"Old.","status":"done"}]}""")]
    [InlineData("""{"op":"update","items":[{"id":"t5","status":"done"},{"text":"New.","status":"done"}]}""")]
    [InlineData("""{"op":"add","items":[{"id":"d1","text":"Made-up id.","status":"done"}]}""")]
    public void Every_op_of_todo_with_its_members_is_accepted(string arguments) =>
        Assert.True(Catalog.TryPrepare("todo", Json(arguments), out _, out _));

    [Theory]
    [InlineData("""{"op":"add"}""", "$/text: op add needs the item's text, or items: [{\"text\": ...}, ...] for several")]
    [InlineData("""{"op":"add","id":"tdo_00000000000000000000000000000001","text":"x"}""", "$/id: op add makes a new item and its id; to change an item, send op update with its id")]
    [InlineData("""{"op":"add","items":[{"text":"a"},{"status":"done"}]}""", "$/items/1: each item needs id or exact match_text to change an item, or text to add a new one")]
    [InlineData("""{"op":"add","items":[{"text":"a","status":"started"}]}""", "$/items/0/status: expected one of cancelled, done, in_progress, open")]
    [InlineData("""{"op":"list","text":"x"}""", "$/text: op list takes no other argument; it returns the whole list")]
    [InlineData("""{"op":"list","status":"open"}""", "$/status: op list takes no other argument")]
    [InlineData("""{"op":"update","status":"done"}""", "$/id: op update needs the item's id or exact match_text")]
    [InlineData("""{"op":"update","items":[{"status":"done"}]}""", "$/items/0: each item needs id or exact match_text to change an item, or text to add a new one")]
    public void A_todo_call_that_lacks_what_its_op_needs_is_refused_with_what_to_send(string arguments, string problem) =>
        Refused("todo", arguments, problem);

    /// <summary>
    /// The words models write for a status are taken, in an item and in the call alike, and the call is recorded with the schema's word
    /// (2026-12-10: most first calls of a local Qwen added items "pending").
    /// </summary>
    [Theory]
    [InlineData("pending", "open")]
    [InlineData("todo", "open")]
    [InlineData("not_started", "open")]
    [InlineData("in-progress", "in_progress")]
    [InlineData("in progress", "in_progress")]
    [InlineData("doing", "in_progress")]
    [InlineData("Active", "in_progress")]
    [InlineData("completed", "done")]
    [InlineData("complete", "done")]
    [InlineData(" finished ", "done")]
    [InlineData("canceled", "cancelled")]
    [InlineData("DONE", "done")]
    public void A_status_in_another_common_word_is_taken_and_recorded_in_the_schemas_word(string given, string recorded)
    {
        Assert.True(Catalog.TryPrepare("todo", Json($$"""{"op":"add","items":[{"text":"a","status":"{{given}}"},{"text":"b"}]}"""), out PreparedToolCall? batch, out _));
        Assert.True(Catalog.TryPrepare("todo", Json($$"""{"op":"update","id":"tdo_00000000000000000000000000000001","status":"{{given}}"}"""), out PreparedToolCall? single, out _));

        Assert.Equal($$"""{"items":[{"status":"{{recorded}}","text":"a"},{"text":"b"}],"op":"add"}""", System.Text.Encoding.UTF8.GetString(batch.ArgsCanonical.Span));
        Assert.Equal($$"""{"id":"tdo_00000000000000000000000000000001","op":"update","status":"{{recorded}}"}""", System.Text.Encoding.UTF8.GetString(single.ArgsCanonical.Span));
    }

    [Fact]
    public void The_schema_names_the_four_statuses_for_an_item_of_items_as_for_the_call()
    {
        JsonElement properties = Catalog.Entries.Single(static entry => entry.Name is "todo").InputSchema.GetProperty("properties");
        JsonElement item = properties.GetProperty("items").GetProperty("items").GetProperty("properties");

        Assert.Equal(properties.GetProperty("status").GetProperty("enum").GetRawText(), item.GetProperty("status").GetProperty("enum").GetRawText());
        Assert.False(item.TryGetProperty("position", out _));
    }

    [Theory]
    [InlineData("""{"op":"update","id":"tdo_00000000000000000000000000000001","status":"reopened"}""")]
    [InlineData("""{"op":"add","text":"x","position":-1}""")]
    [InlineData("""{"op":"add","text":"x","position":10001}""")]
    [InlineData("""{"op":"add","text":""}""")]
    public void A_todo_call_its_schema_refuses_is_refused(string arguments) =>
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("todo", arguments).Code);

    [Theory]
    [InlineData("""{"op":"list"}""")]
    [InlineData("""{"op":"read","id":"art_00000000000000000000000000000001"}""")]
    [InlineData("""{"op":"read","id":"art_00000000000000000000000000000001","offset":0,"length":2048}""")]
    [InlineData("""{"op":"read","id":"art_00000000000000000000000000000001","length":32768}""")]
    [InlineData("""{"op":"search","query":"x"}""")]
    [InlineData("""{"op":"search","query":"x","id":"art_00000000000000000000000000000001","limit":50}""")]
    [InlineData("""{"op":"lease","id":"art_00000000000000000000000000000001","minutes":1}""")]
    [InlineData("""{"op":"lease","id":"art_00000000000000000000000000000001","minutes":1440}""")]
    [InlineData("""{"op":"release","id":"art_00000000000000000000000000000001"}""")]
    public void Every_op_of_artifact_with_its_members_is_accepted(string arguments) =>
        Assert.True(Catalog.TryPrepare("artifact", Json(arguments), out _, out _));

    [Theory]
    [InlineData("""{"op":"read"}""", "$/id: op read needs it")]
    [InlineData("""{"op":"search"}""", "$/query: op search needs it")]
    [InlineData("""{"op":"lease"}""", "$/id: op lease needs it")]
    [InlineData("""{"op":"release"}""", "$/id: op release needs it")]
    [InlineData("""{"op":"list","id":"art_00000000000000000000000000000001"}""", "$/id: op list takes only")]
    [InlineData("""{"op":"release","id":"art_00000000000000000000000000000001","minutes":5}""", "$/minutes: op release takes only")]
    [InlineData("""{"op":"lease","id":"art_00000000000000000000000000000001","query":"x"}""", "$/query: op lease takes only")]
    [InlineData("""{"op":"read","id":"art_00000000000000000000000000000001","limit":5}""", "$/limit: op read takes only")]
    [InlineData("""{"op":"search","query":"x","offset":5}""", "$/offset: op search takes only")]
    public void An_artifact_call_with_a_member_its_op_does_not_take_or_lacks_is_refused(string arguments, string problem) =>
        Refused("artifact", arguments, problem);

    [Theory]
    [InlineData("""{"id":"art_00000000000000000000000000000001","offset":32000,"length":16000}""", """{"id":"art_00000000000000000000000000000001","length":16000,"offset":32000,"op":"read"}""")]
    [InlineData("""{"id":"art_00000000000000000000000000000001","lines":"120-180"}""", """{"id":"art_00000000000000000000000000000001","lines":"120-180","op":"read"}""")]
    public void An_artifact_call_with_an_id_and_a_part_but_no_op_is_a_read(string arguments, string recorded)
    {
        // Dev run of 2026-12-10: refused with "$: 'op' is required", although read is the only op that takes these members.
        Assert.True(Catalog.TryPrepare("artifact", Json(arguments), out PreparedToolCall? call, out _));
        Assert.Equal(recorded, System.Text.Encoding.UTF8.GetString(call.ArgsCanonical.Span));
    }

    [Theory]
    [InlineData("""{"id":"art_00000000000000000000000000000001"}""")]
    [InlineData("""{"id":"art_00000000000000000000000000000001","minutes":5}""")]
    [InlineData("""{"id":"art_00000000000000000000000000000001","offset":0,"query":"x"}""")]
    [InlineData("""{"offset":0,"length":2048}""")]
    public void An_artifact_call_without_an_op_that_is_not_plainly_a_read_is_still_refused(string arguments) =>
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("artifact", arguments).Code);

    [Theory]
    [InlineData("""{"op":"delete","id":"art_00000000000000000000000000000001"}""")]
    [InlineData("""{"op":"read","id":"art_00000000000000000000000000000001","offset":-1}""")]
    [InlineData("""{"op":"read","id":"art_00000000000000000000000000000001","length":0}""")]
    [InlineData("""{"op":"search","query":""}""")]
    [InlineData("""{"op":"lease","id":"art_00000000000000000000000000000001","minutes":-1}""")]
    public void An_artifact_call_its_schema_refuses_is_refused(string arguments) =>
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("artifact", arguments).Code);

    /// <summary>The schema states the ranges the Kernel takes (2026-12-10), rather than wider ones it narrowed without a word.</summary>
    [Theory]
    [InlineData("artifact", """{"op":"read","id":"art_00000000000000000000000000000001","length":2047}""", "$/length: expected an integer from 2048 to 32768")]
    [InlineData("artifact", """{"op":"read","id":"art_00000000000000000000000000000001","length":32769}""", "$/length: expected an integer from 2048 to 32768")]
    [InlineData("artifact", """{"op":"search","query":"x","limit":51}""", "$/limit: expected an integer from 1 to 50")]
    [InlineData("artifact", """{"op":"lease","id":"art_00000000000000000000000000000001","minutes":0}""", "$/minutes: expected an integer from 1 to 1440")]
    [InlineData("artifact", """{"op":"lease","id":"art_00000000000000000000000000000001","minutes":1441}""", "$/minutes: expected an integer from 1 to 1440")]
    [InlineData("source_context", """{"excerpts":[{"path":"a.txt","start":1,"end":2}],"maxChars":3999}""", "$/maxChars: expected an integer from 4000 to 24000")]
    [InlineData("source_context", """{"excerpts":[{"path":"a.txt","start":1,"end":2}],"maxChars":24001}""", "$/maxChars: expected an integer from 4000 to 24000")]
    public void A_number_outside_the_range_the_tool_takes_is_refused_with_that_range(string tool, string arguments, string problem) =>
        Assert.EndsWith(": " + problem + ".", Failure(tool, arguments).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData("""{"op":"add","scope":"workspace","kind":"fact","text":"x"}""", DurableState.Workspace)]
    [InlineData("""{"op":"add","scope":"user","kind":"style","text":"x","priority":"core","component":"c","sources":["episode:epi_00000000000000000000000000000001"]}""", DurableState.User)]
    [InlineData("""{"op":"update","scope":"workspace","id":"mem_00000000000000000000000000000001","priority":"normal"}""", DurableState.Workspace)]
    [InlineData("""{"op":"archive","scope":"user","id":"mem_00000000000000000000000000000001"}""", DurableState.User)]
    [InlineData("""{"op":"list"}""", DurableState.None)]
    [InlineData("""{"op":"list","scope":"user"}""", DurableState.None)]
    [InlineData("""{"op":"add","text":"x"}""", DurableState.Workspace)]
    [InlineData("""{"op":"update","id":"mem_00000000000000000000000000000001","kind":"style"}""", DurableState.Workspace)]
    [InlineData("""{"op":"restore","id":"mem_00000000000000000000000000000001"}""", DurableState.Workspace)]
    [InlineData("""{"op":"list","query":"build"}""", DurableState.None)]
    public void Every_op_of_memory_is_accepted_with_the_durable_state_of_its_scope(string arguments, DurableState durable)
    {
        Assert.True(Catalog.TryPrepare("memory", Json(arguments), out PreparedToolCall? call, out _));
        Assert.Equal(durable, call.DurableState);
    }

    [Theory]
    [InlineData("""{"op":"add","scope":"workspace","kind":"fact"}""", "$/text: op add needs it")]
    [InlineData("""{"op":"add","scope":"workspace","kind":"fact","text":"x","id":"mem_00000000000000000000000000000001"}""", "$/id: op add takes only")]
    [InlineData("""{"op":"update","scope":"workspace","id":"mem_00000000000000000000000000000001"}""", "op update changes at least one of kind, text, priority, component, sources")]
    [InlineData("""{"op":"restore","scope":"workspace"}""", "$/id: op restore needs it")]
    [InlineData("""{"op":"archive","scope":"workspace"}""", "$/id: op archive needs it")]
    [InlineData("""{"op":"archive","scope":"workspace","id":"mem_00000000000000000000000000000001","text":"x"}""", "$/text: op archive takes only")]
    [InlineData("""{"op":"list","kind":"fact"}""", "$/kind: op list takes only")]
    public void A_memory_call_with_a_member_its_op_does_not_take_or_lacks_is_refused(string arguments, string problem) =>
        Refused("memory", arguments, problem);

    [Fact]
    public void A_memory_entry_is_at_most_400_units_with_at_most_8_sources_in_one_of_two_scopes()
    {
        string sources = string.Join(",", Enumerable.Range(1, 9).Select(static n => $"\"episode:epi_{n:D32}\""));
        Assert.True(Catalog.TryPrepare("memory", Json($$"""{"op":"add","scope":"workspace","kind":"fact","text":"{{new string('t', 400)}}"}"""), out _, out _));
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("memory", $$"""{"op":"add","scope":"workspace","kind":"fact","text":"{{new string('t', 401)}}"}""").Code);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("memory", $$"""{"op":"add","scope":"workspace","kind":"fact","text":"x","sources":[{{sources}}]}""").Code);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("memory", """{"op":"add","scope":"session","kind":"fact","text":"x"}""").Code);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("memory", """{"op":"add","scope":"workspace","kind":"rumour","text":"x"}""").Code);
    }

    [Theory]
    [InlineData("""{"op":"open","title":"Fix it"}""", DurableState.Workspace)]
    [InlineData("""{"op":"close","outcome":"abandoned"}""", DurableState.Workspace)]
    [InlineData("""{"op":"close","outcome":"partial","claims":[{"kind":"fact","statement":"x","sources":["file:a.cs@sha256:00"],"confidence":"low"}]}""", DurableState.Workspace)]
    [InlineData("""{"op":"search","query":"cache"}""", DurableState.None)]
    [InlineData("""{"op":"search","query":"cache","limit":10}""", DurableState.None)]
    public void Every_op_of_episode_is_accepted_and_what_outlives_the_session_says_so(string arguments, DurableState durable)
    {
        Assert.True(Catalog.TryPrepare("episode", Json(arguments), out PreparedToolCall? call, out _));
        Assert.Equal(durable, call.DurableState);
    }

    [Theory]
    [InlineData("""{"op":"open"}""", "$/title: op open needs it")]
    [InlineData("""{"op":"close"}""", "$/outcome: op close needs it")]
    [InlineData("""{"op":"search"}""", "$/query: op search needs it")]
    [InlineData("""{"op":"open","title":"x","outcome":"failed"}""", "$/outcome: op open takes only")]
    [InlineData("""{"op":"close","outcome":"failed","title":"x"}""", "$/title: op close takes only")]
    [InlineData("""{"op":"search","query":"x","claims":[]}""", "$/claims: op search takes only")]
    public void An_episode_call_with_a_member_its_op_does_not_take_or_lacks_is_refused(string arguments, string problem) =>
        Refused("episode", arguments, problem);

    [Fact]
    public void An_episode_has_a_title_of_at_most_200_units_at_most_20_closed_claims_and_a_search_at_most_10_results()
    {
        string claims = string.Join(",", Enumerable.Range(1, 21).Select(static _ => """{"kind":"fact","statement":"x"}"""));
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("episode", $$"""{"op":"open","title":"{{new string('t', 201)}}"}""").Code);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("episode", $$"""{"op":"close","outcome":"failed","claims":[{{claims}}]}""").Code);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("episode", """{"op":"close","outcome":"won"}""").Code);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("episode", """{"op":"close","outcome":"failed","claims":[{"kind":"fact","statement":"x","extra":1}]}""").Code);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("episode", """{"op":"search","query":"x","limit":11}""").Code);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Failure("episode", """{"op":"search","query":"x","limit":0}""").Code);
        Assert.True(Catalog.TryPrepare("episode", Json($$"""{"op":"open","title":"{{new string('t', 200)}}"}"""), out _, out _));
    }

    [Fact]
    public void A_page_read_is_shown_as_its_text_after_one_line_that_says_where_it_is()
    {
        ToolSpec spec = new ArtifactSpec();
        ToolReceipt page = Receipt("""{"artifact":"art_1","offset":10,"bytes":5,"total":30,"next":15,"text":"hello"}""");
        ToolReceipt last = Receipt("""{"artifact":"art_1","offset":25,"bytes":5,"total":30,"next":null,"text":"world"}""");
        ToolReceipt list = Receipt("""{"artifacts":[],"more":0}""");

        Assert.Equal("artifact art_1: bytes 10 to 15 of 30; next offset 15\nhello", spec.Render(page));
        Assert.Equal("artifact art_1: bytes 25 to 30 of 30; the end\nworld", spec.Render(last));
        Assert.Equal("""{"artifacts":[],"more":0}""", spec.Render(list));

        // A read the context window made shorter than its length says so (2026-12-10).
        ToolReceipt cut = Receipt("""{"fits":4096,"artifact":"art_1","offset":0,"bytes":4096,"total":30000,"next":4096,"text":"x"}""");
        Assert.Equal("artifact art_1: bytes 0 to 4096 of 30000; next offset 4096\nat most 4096 bytes a read fit this context, not the length asked\nx", spec.Render(cut));
    }

    [Fact]
    public void The_kernel_tools_change_session_state_only_from_the_read_only_tier_in_every_working_phase()
    {
        foreach (ToolCatalogEntry entry in Catalog.Entries.Where(static entry => entry.Name is "task_state" or "todo" or "artifact"))
        {
            Assert.Equal((ToolEffect.StateOnly, Domain.Containment.ContainmentTier.ReadOnly, false, DurableState.Session, false), (entry.Effect, entry.MinTier, entry.MutatesWorkspace, entry.DurableState, entry.Egress));
            Assert.Equal([GoalPhase.Planning, GoalPhase.Executing, GoalPhase.Verifying], entry.Phases);
        }
    }

    private static void Refused(string tool, string arguments, string problem)
    {
        ToolFailure failure = Failure(tool, arguments);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, failure.Code);
        Assert.Contains(problem, failure.Message, StringComparison.Ordinal);
    }

    private static ToolFailure Failure(string tool, string arguments)
    {
        Assert.False(Catalog.TryPrepare(tool, Json(arguments), out _, out ToolFailure? failure));
        return failure;
    }

    private static ToolReceipt Receipt(string data) => new("artifact", Domain.StateMachines.EffectCertainty.None, null, null, [], Json(data));

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
