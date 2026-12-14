using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Tools.Data;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>source_context</c> tool (design spec P4.4 contract 7; plan revision 38,
/// design notes S5): a capsule of at most 8 file excerpts, each with the file it came from
/// as <c>file:&lt;path&gt;@sha256:&lt;hex&gt;</c> and the lines it shows. The tool host reads every file through the
/// workspace handle; from then on every request's inspection table says whether each file is still as it was read.
/// </summary>
internal sealed class SourceContextSpec : ToolSpec
{
    private const string Description =
        "Read line ranges (start and end, from 1) of workspace files in at most maxChars characters (default 12,000), each "
        + "with its source file:<path>@sha256:<hex> for task_state, memory and episode to cite. An excerpt is current, "
        + "missing (no such file) or invalid (not text, over 8 MiB, or starting after the end); one that does not fit is cut at a "
        + "line and says so.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["excerpts"],
          "properties": {
            "excerpts": {
              "type": "array",
              "minItems": 1,
              "maxItems": 8,
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["path", "start", "end"],
                "properties": {
                  "path": { "type": "string", "minLength": 1 },
                  "start": { "type": "integer", "minimum": 1 },
                  "end": { "type": "integer", "minimum": 1 }
                }
              }
            },
            "maxChars": { "type": "integer", "minimum": 4000, "maximum": 24000 }
          }
        }
        """;

    public SourceContextSpec()
        : base(Describe(ToolNames.SourceContext, Description, InputSchema, ToolEffect.Read, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, []))
    {
    }

    /// <summary>Every path is a workspace path, and every range ends at or after it starts.</summary>
    public override string? Check(JsonElement arguments)
    {
        int index = 0;
        foreach (JsonElement excerpt in arguments.GetProperty("excerpts").EnumerateArray())
        {
            if (CheckPath(excerpt, "path") is { } refused)
            {
                return refused.Replace("$/path", $"$/excerpts/{index}/path", StringComparison.Ordinal);
            }

            if (excerpt.GetProperty("end").GetInt32() < excerpt.GetProperty("start").GetInt32())
            {
                return $"$/excerpts/{index}: end is before start";
            }

            index++;
        }

        return null;
    }

    /// <summary>Each excerpt after one line naming its file, its lines and its status.</summary>
    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<SourceContextData>(receipt.Data) is not { } data)
        {
            return receipt.Data.GetRawText();
        }

        var text = new StringBuilder();
        foreach (Excerpt excerpt in data.Excerpts)
        {
            text.Append(excerpt.File ?? excerpt.Path);
            if (excerpt.Lines is { } lines)
            {
                text.Append(" lines ").Append(lines);
            }

            text.Append(" (").Append(excerpt.Status).Append(excerpt.Truncated ? ", cut to fit" : string.Empty).Append(")\n");
            if (excerpt.Text.Length > 0)
            {
                text.Append(excerpt.Text).Append('\n');
            }
        }

        return text.ToString();
    }
}
