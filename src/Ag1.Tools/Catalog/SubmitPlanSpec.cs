using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Tools;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>submit_plan</c> tool (design spec P4.4 contract 16; plan revision 43, G4; drafts of 2026-12-10). A Kernel tool with
/// <c>todo</c>'s shapes: while a goal is planned it drafts the plan step by step in the journal, then submits it for the owner's answer,
/// which alone asks. The owner's answer is the acceptance, bound to the whole plan through the action digest; a plan grants nothing.
/// The members of a step are checked by the Kernel, which names each one that is wrong and what it takes.
/// </summary>
internal sealed class SubmitPlanSpec : ToolSpec
{
    private const string Description =
        "While a goal is planned, draft its plan as you read, shown in <plan>. op add a step (text: at most 400 characters, produces: files, check: a shell "
        + "command that exits 0 when done, expect: text its output must contain, after: step ids, spec: FILE:first-last), or several "
        + "with items; op update (id and members); op cancel (id); op decide (text, at most 400 characters) for a decision steps share; op list. "
        + "op submit (title) puts the draft to the user once the harness's checks pass. Accepted, the goal works it step by step; op cancel (id, reason) cancels a step.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["op"],
          "properties": {
            "op": { "type": "string", "enum": ["add", "update", "cancel", "decide", "list", "submit"] },
            "id": { "type": "string" },
            "text": { "type": "string" },
            "produces": { "type": "array", "items": { "type": "string" } },
            "exports": { "type": "array", "items": { "type": "string" } },
            "check": { "type": "string" },
            "expect": { "type": "string" },
            "verifier": { "type": "string" },
            "after": { "type": "array", "items": { "type": "string" } },
            "spec": { "type": "array", "items": { "type": "string" } },
            "group": { "type": "string" },
            "items": {
              "type": "array",
              "maxItems": 50,
              "items": {
                "type": "object",
                "additionalProperties": false,
                "properties": {
                  "id": { "type": "string" },
                  "text": { "type": "string" },
                  "produces": { "type": "array", "items": { "type": "string" } },
                  "exports": { "type": "array", "items": { "type": "string" } },
                  "check": { "type": "string" },
                  "expect": { "type": "string" },
                  "verifier": { "type": "string" },
                  "after": { "type": "array", "items": { "type": "string" } },
                  "spec": { "type": "array", "items": { "type": "string" } },
                  "group": { "type": "string" }
                }
              }
            },
            "title": { "type": "string" },
            "reason": { "type": "string" }
          }
        }
        """;

    public SubmitPlanSpec()
        : base(Describe(ToolNames.SubmitPlan, Description, InputSchema, ToolEffect.StateOnly, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, ["op"])
            with
        { DurableState = DurableState.Session })
    {
    }

    /// <summary>The call as an approver would see it; the Kernel describes a submitted plan itself, from its draft.</summary>
    public override IReadOnlyList<ApprovalField> Describe(JsonElement arguments, ToolHostEnvironment environment, string? preview) =>
        [new("Plan", arguments.TryGetProperty("title", out JsonElement title) && title.ValueKind == JsonValueKind.String ? title.GetString()! : string.Empty)];

    public override string Render(ToolReceipt receipt) => receipt.Data.GetRawText();
}
