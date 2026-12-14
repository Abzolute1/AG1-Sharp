using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>verdict</c> tool (2026-12-10): how the independent review of a goal ends. Each finding and each checked entry quotes the goal's
/// words and the work's, and says where each stands; the Kernel checks every quote before the verdict counts and answers the call with
/// what did not verify, so the reviewer can correct it. Offered only to the reviewer, never in the default catalog.
/// </summary>
internal sealed class VerdictSpec : ToolSpec
{
    /// <summary>The most findings one verdict gives.</summary>
    public const int MostFindings = 30;

    /// <summary>The most checked entries one verdict gives.</summary>
    public const int MostChecked = 40;

    private const string Description =
        "End the review. findings: each departure of the work from the goal. checked: each requirement you verified. In both, requirement "
        + "and evidence are exact copies; requirementAt is goal or path:line; evidenceAt is path:line, or command with command as you ran it. "
        + "A finding adds difference, one sentence. Every quote is checked; what does not verify comes back to be corrected.";

    private const string EntrySchema = """
        "requirement": { "type": "string", "minLength": 1, "maxLength": 2000 },
        "requirementAt": { "type": "string", "minLength": 1, "maxLength": 300 },
        "evidence": { "type": "string", "minLength": 1, "maxLength": 4000 },
        "evidenceAt": { "type": "string", "minLength": 1, "maxLength": 300 },
        "command": { "type": "string", "minLength": 1, "maxLength": 2000 }
        """;

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["findings", "checked"],
          "properties": {
            "findings": { "type": "array", "maxItems": 30, "items": { "type": "object", "additionalProperties": false,
              "required": ["requirement", "requirementAt", "evidence", "evidenceAt", "difference"],
              "properties": { ENTRY, "difference": { "type": "string", "minLength": 1, "maxLength": 600 } } } },
            "checked": { "type": "array", "maxItems": 40, "items": { "type": "object", "additionalProperties": false,
              "required": ["requirement", "requirementAt", "evidence", "evidenceAt"],
              "properties": { ENTRY } } }
          }
        }
        """;

    public VerdictSpec()
        : base(Describe(ToolNames.Verdict, Description, InputSchema.Replace("ENTRY", EntrySchema, StringComparison.Ordinal), ToolEffect.StateOnly, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, []))
    {
    }

    /// <summary>An entry whose evidence is a command names the command.</summary>
    public override string? Check(JsonElement arguments)
    {
        foreach (string list in (string[])["findings", "checked"])
        {
            int number = 0;
            foreach (JsonElement entry in arguments.GetProperty(list).EnumerateArray())
            {
                number++;
                bool command = string.Equals(Text(entry, "evidenceAt")?.Trim(), "command", StringComparison.OrdinalIgnoreCase);
                if (command && Text(entry, "command") is null)
                {
                    return $"{list}[{number}] has evidenceAt command and no command: give the command as you ran it";
                }
            }
        }

        return null;
    }

    /// <summary>The Kernel's answer: what verified, what did not and why, and whether the verdict is final.</summary>
    public override string Render(ToolReceipt receipt) =>
        receipt.Data.ValueKind == JsonValueKind.Object && Text(receipt.Data, "message") is { } message ? message : receipt.Data.GetRawText();
}
