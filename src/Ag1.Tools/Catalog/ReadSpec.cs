using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Tools.Data;

namespace Ag1.Tools.Catalog;

/// <summary>The <c>read</c> tool.</summary>
internal sealed class ReadSpec : ToolSpec
{
    private const string Description =
        "Read a text file (UTF-8, or UTF-16 with a byte order mark): up to 2000 numbered lines, the file's sha256 (write and edit "
        + "check it), its encoding when not plain UTF-8, and the offset to continue from when more lines follow. Lines over 4 KiB are cut.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["path"],
          "properties": {
            "path": { "type": "string", "minLength": 1 },
            "offset": { "type": "integer", "minimum": 1, "description": "First line, from 1." },
            "limit": { "type": "integer", "minimum": 1, "maximum": 2000, "description": "Lines to return. Default 2000." }
          }
        }
        """;

    public ReadSpec()
        : base(Describe(ToolNames.Read, Description, InputSchema, ToolEffect.Read, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, ["path"]))
    {
    }

    /// <inheritdoc />
    public override (string Name, bool Optional)? ForgivenPath => ("path", false);

    /// <summary>A path that starts with <c>skill:</c> names a skill, which the Kernel reads from the Host (skills of 2026-12-10); any other is a workspace path.</summary>
    public override string? Check(JsonElement arguments) =>
        Text(arguments, "path") is { } path && (path.StartsWith(SkillPrefix, StringComparison.Ordinal) || path.Replace('/', '\\').Contains(SkillStagedFolder, StringComparison.OrdinalIgnoreCase))
            ? null
            : CheckPath(arguments, "path");

    /// <summary>The folder where a session's skills are (the Kernel's <c>SkillOrder.StagedFolder</c>): a path through it reads a file of the skill.</summary>
    public const string SkillStagedFolder = "\\skills-staged\\";

    /// <summary>What a path that names a skill starts with.</summary>
    public const string SkillPrefix = "skill:";

    public override ResultSource? Source(ToolReceipt receipt) =>
        ToolJson.ReadData<ReadData>(receipt.Data) is { LineCount: > 0 } data
            ? new ResultSource(data.Path, data.Sha256, data.FirstLine, data.FirstLine + data.LineCount - 1)
            : null;

    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<ReadData>(receipt.Data) is not { } data)
        {
            return receipt.Data.GetRawText();
        }

        var text = new StringBuilder();
        text.Append("path: ").Append(data.Path).Append('\n').Append("sha256: ").Append(data.Sha256).Append('\n');
        text.Append(data.Encoding switch
        {
            // Plain UTF-8 is what a model assumes, so only another encoding is named.
            null or "utf-8" => string.Empty,
            ReadData.NotUtf8 => "encoding: not UTF-8 (perhaps a legacy code page); bytes that are not UTF-8 are shown as U+FFFD, and edit cannot change the file\n",
            { } named => $"encoding: {named}; write and edit keep it\n",
        });
        if (data.TotalLines == 0)
        {
            return text.Append("the file is empty\n").ToString();
        }

        if (data.LineCount == 0)
        {
            return text.Append(CultureInfo.InvariantCulture, $"no lines returned: the file has {data.TotalLines} lines\n").ToString();
        }

        text.Append(CultureInfo.InvariantCulture, $"lines {data.FirstLine}-{data.FirstLine + data.LineCount - 1} of {data.TotalLines}");
        if (data.NextOffset is { } next)
        {
            text.Append(CultureInfo.InvariantCulture, $"; more follow, continue with offset {next}");
        }

        return text.Append(data.Truncated && data.NextOffset is null ? "; long lines were cut" : string.Empty).Append('\n').Append(data.Text).ToString();
    }
}
