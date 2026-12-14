using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>task_state</c> tool (design spec P4.4 contracts 2 and 3; plan revision 36,
/// design notes). A Kernel tool: it changes the session's task state in the journal
/// and nothing else, and the Kernel runs it without the tool host.
/// </summary>
internal sealed class TaskStateSpec : ToolSpec
{
    private const string Description =
        "Notes of a goal's work kept in view when older messages are shortened, shown in <task_state> and <focus>: decisions, "
        + "results, failures, facts and your next action (steps go in todo, lessons for later sessions in memory). op add records an entry; update, resolve or "
        + "supersede one; set_focus sets the focus; get returns them. Facts, observations, constraints, results and failures cite a source "
        + "(file:<path>@sha256:<hex>, artifact:<id>, receipt:<opn id>, verify:<vrf id>, episode:<id>); other kinds need none. A checkpoint is a result citing a "
        + "passed verify: receipt; a blocker is an active failure.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["op"],
          "properties": {
            "op": { "type": "string", "enum": ["add", "update", "resolve", "supersede", "set_focus", "get"] },
            "id": { "type": "string", "minLength": 1, "maxLength": 64, "description": "ent_..., for update, resolve, supersede." },
            "by": { "type": "string", "minLength": 1, "maxLength": 64, "description": "supersede: the replacing entry." },
            "kind": { "type": "string", "enum": ["fact", "observation", "hypothesis", "decision", "constraint", "assumption", "result", "failure"] },
            "statement": { "type": "string", "minLength": 1, "maxLength": 600 },
            "confidence": { "type": "string", "enum": ["low", "medium", "high"] },
            "reason": { "type": "string", "minLength": 1, "maxLength": 600 },
            "sources": { "type": "array", "maxItems": 10, "items": { "type": "string", "minLength": 1, "maxLength": 1200 } },
            "objective": { "type": "string", "minLength": 1, "maxLength": 600 },
            "phase": { "type": "string", "minLength": 1, "maxLength": 600 },
            "subgoal": { "type": "string", "minLength": 1, "maxLength": 600 },
            "next_action": { "type": "string", "minLength": 1, "maxLength": 600 },
            "blocker_id": { "type": "string", "minLength": 1, "maxLength": 64 },
            "checkpoint_id": { "type": "string", "minLength": 1, "maxLength": 64 }
          }
        }
        """;

    private static readonly string[] EntryMembers = ["kind", "statement", "confidence", "reason", "sources"];
    private static readonly string[] FocusMembers = ["objective", "phase", "subgoal", "next_action", "blocker_id", "checkpoint_id"];

    public TaskStateSpec()
        : base(Describe(ToolNames.TaskState, Description, InputSchema, ToolEffect.StateOnly, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, ["op"])
            with
        { DurableState = DurableState.Session })
    {
    }

    /// <summary>The members each <c>op</c> may give; the first set must all be there, of the second at least one.</summary>
    public override string? Check(JsonElement arguments)
    {
        string op = Text(arguments, "op")!;
        (string[] Required, string[] Allowed, bool OneOfRequired) shape = op switch
        {
            "add" => (["kind", "statement"], ["kind", "statement", "confidence", "reason", "sources"], false),
            "update" => (["id"], ["id", "statement", "confidence", "reason", "sources"], true),
            "resolve" => (["id"], ["id"], false),
            "supersede" => (["id", "by"], ["id", "by"], false),
            "set_focus" => ([], FocusMembers, false),
            _ => ([], [], false),
        };
        return Members.Check(arguments, op, shape.Required, ["op", .. shape.Allowed], shape.OneOfRequired ? EntryMembers[1..] : null);
    }

    public override string Render(ToolReceipt receipt) => receipt.Data.GetRawText();
}
