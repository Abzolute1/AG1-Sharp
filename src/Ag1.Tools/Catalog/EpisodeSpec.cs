using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>episode</c> tool (design spec P4.4 contract 5; plan revision 38, design notes
/// S4). A Kernel tool: it brackets a stretch of work and closes it with its outcome and claims, which later sessions of
/// the workspace find with search. What it writes outlives the session, so in a tainted session fixed rule F-4 asks.
/// </summary>
internal sealed class EpisodeSpec : ToolSpec
{
    private const string Description =
        "A record of one larger piece of work for later sessions of this workspace (memory holds single lessons): open it when the "
        + "work starts and close it with what you found; <episodes> shows the closed ones that match each prompt. op open takes a title (one open at "
        + "a time); close takes an outcome and claims, sources as in task_state, completed needing a passed verify: source; search "
        + "finds closed episodes (limit default 5).";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["op"],
          "properties": {
            "op": { "type": "string", "enum": ["open", "close", "search"] },
            "title": { "type": "string", "minLength": 1, "maxLength": 200 },
            "outcome": { "type": "string", "enum": ["completed", "partial", "failed", "abandoned"] },
            "claims": {
              "type": "array",
              "maxItems": 20,
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["kind", "statement"],
                "properties": {
                  "kind": { "type": "string", "enum": ["fact", "observation", "hypothesis", "decision", "constraint", "assumption", "result", "failure"] },
                  "statement": { "type": "string", "minLength": 1, "maxLength": 600 },
                  "sources": { "type": "array", "maxItems": 10, "items": { "type": "string", "minLength": 1, "maxLength": 1200 } },
                  "confidence": { "type": "string", "enum": ["low", "medium", "high"] }
                }
              }
            },
            "query": { "type": "string", "minLength": 1, "maxLength": 400 },
            "limit": { "type": "integer", "minimum": 1, "maximum": 10 }
          }
        }
        """;

    public EpisodeSpec()
        : base(Describe(ToolNames.Episode, Description, InputSchema, ToolEffect.StateOnly, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, ["op"])
            with
        { DurableState = DurableState.Workspace })
    {
    }

    public override string? Check(JsonElement arguments)
    {
        string op = Text(arguments, "op")!;
        return op switch
        {
            "open" => Members.Check(arguments, op, ["title"], ["op", "title"], null),
            "close" => Members.Check(arguments, op, ["outcome"], ["op", "outcome", "claims"], null),
            _ => Members.Check(arguments, op, ["query"], ["op", "query", "limit"], null),
        };
    }

    /// <summary>What open and close write outlives the session; a search changes nothing.</summary>
    public override DurableState DurableStateOf(JsonElement arguments) =>
        string.Equals(Text(arguments, "op"), "search", StringComparison.Ordinal) ? DurableState.None : DurableState.Workspace;

    public override string Render(ToolReceipt receipt) => receipt.Data.GetRawText();
}
