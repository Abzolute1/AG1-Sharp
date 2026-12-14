using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>submit_summary</c> tool (design spec P4.4 contract 13; plan revision 48,
/// design notes C7). The model calls it only when the harness compacts the context and
/// asks for a summary; the harness checks the summary and decides whether it stands in for the earlier messages. Any
/// other call is refused.
/// </summary>
internal sealed class SubmitSummarySpec : ToolSpec
{
    private const string Description =
        "Only when the harness asks you to summarise the conversation (refused otherwise). failedApproaches says why each failed, "
        + "so it is not tried again; openItems lists by id every active task-state entry, open todo, leased artifact, the open "
        + "episode and the goal; fileRefs the files that matter, each item exactly one workspace-relative path (no range, wildcard "
        + "or prose); evidenceRefs artifact and receipt ids. The harness checks that "
        + "nothing open is left out before the summary replaces the earlier messages, which stay in the journal.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["objective", "currentState", "nextSteps", "failedApproaches", "decisions", "openItems", "fileRefs", "evidenceRefs"],
          "properties": {
            "objective": { "type": "string", "minLength": 1, "maxLength": 2000 },
            "currentState": { "type": "string", "minLength": 1, "maxLength": 2000 },
            "nextSteps": { "type": "array", "maxItems": 20, "items": { "type": "string", "minLength": 1, "maxLength": 400 } },
            "failedApproaches": { "type": "array", "maxItems": 20, "items": { "type": "string", "minLength": 1, "maxLength": 600 } },
            "decisions": { "type": "array", "maxItems": 50, "items": { "type": "string", "minLength": 1, "maxLength": 600 } },
            "openItems": { "type": "array", "maxItems": 200, "items": { "type": "string", "minLength": 1, "maxLength": 200 } },
            "fileRefs": { "type": "array", "maxItems": 100, "items": { "type": "string", "minLength": 1, "maxLength": 400 } },
            "evidenceRefs": { "type": "array", "maxItems": 200, "items": { "type": "string", "minLength": 1, "maxLength": 200 } }
          }
        }
        """;

    public SubmitSummarySpec()
        : base(Describe(ToolNames.SubmitSummary, Description, InputSchema, ToolEffect.StateOnly, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, [])
            with
        { DurableState = DurableState.Session })
    {
    }

    public override string Render(ToolReceipt receipt) => receipt.Data.GetRawText();
}
