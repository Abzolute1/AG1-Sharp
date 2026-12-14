using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>complete</c> tool (design spec P4.4 contract 10; plan revision 46, design notes
/// T1). A Kernel tool: it asks for the completion transaction of the goal that is being verified. The harness makes
/// every check itself; the model's summary is its own account and decides nothing.
/// </summary>
internal sealed class CompleteSpec : ToolSpec
{
    private const string Description =
        "End the goal. If it has no pinned verifier, pass evidence: [] exactly: do not cite file hashes, operation ids, or reads, "
        + "because it goes to the owner's review. Otherwise cite as evidence the passed receipts (vrf_...) that check made of the "
        + "goal's verifiers, one per pinned build and test. A change to the workspace after a check makes its receipt stale; then run check again after your last "
        + "change and cite the new receipts. Only while the goal is verifying (or executing, with no verifier) and no job of the "
        + "goal runs; otherwise refused with what to do instead. The harness checks nothing of the goal still runs, each receipt "
        + "passed and belongs to the goal, every pinned verifier has one, the configuration and sources are as verified, and no "
        + "protected file changed: then the goal is completed. Otherwise it is rejected and you continue, or it goes to the user's "
        + "review. summary is shown to the user as your account.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["summary", "evidence"],
          "properties": {
            "summary": { "type": "string", "minLength": 1, "maxLength": 4000 },
            "evidence": { "type": "array", "maxItems": 64, "items": { "type": "string", "minLength": 1, "maxLength": 64 } }
          }
        }
        """;

    public CompleteSpec()
        : base(Describe(ToolNames.Complete, Description, InputSchema, ToolEffect.StateOnly, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, [])
            with
        { DurableState = DurableState.Session })
    {
    }

    public override string Render(ToolReceipt receipt) => receipt.Data.GetRawText();
}
