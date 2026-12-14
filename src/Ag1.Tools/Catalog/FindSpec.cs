using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.Tools.Catalog;

/// <summary>The <c>find</c> tool.</summary>
internal sealed class FindSpec : ToolSpec
{
    private const string Description =
        "Find files by name or path; returns workspace paths in name order. What .gitignore, .ag1s/ignore and the built-in names "
        + "(bin, obj, node_modules and the like) leave out is skipped unless includeIgnored, .git always.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["glob"],
          "properties": {
            "glob": { "type": "string", "minLength": 1, "description": "* (within a name), ? (one character), ** (any folders), {a,b}; without a / it matches names at any depth: *.cs, src/**/*.md, *.{cs,csproj}." },
            "path": { "type": "string", "minLength": 1, "description": "The folder. Default: the root." },
            "maxResults": { "type": "integer", "minimum": 1, "maximum": 1000, "description": "Default 200." },
            "includeIgnored": { "type": "boolean" }
          }
        }
        """;

    public FindSpec()
        : base(Describe(ToolNames.Find, Description, InputSchema, ToolEffect.Read, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.ResultBytes, EveryWorkingPhase, ["path", "glob"]))
    {
    }

    /// <inheritdoc />
    public override (string Name, bool Optional)? ForgivenPath => ("path", true);

    public override string? Check(JsonElement arguments)
    {
        try
        {
            _ = GlobPattern.Parse(Text(arguments, "glob")!);
        }
        catch (ToolException invalid)
        {
            return invalid.Message;
        }

        return CheckPath(arguments, "path");
    }

    /// <inheritdoc />
    public override ToolLevel? Level(ToolReceipt receipt) =>
        ToolJson.ReadData<FindData>(receipt.Data) is { Paths.Count: 0 } ? new ToolLevel("notice", "No path matched.") : null;

    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<FindData>(receipt.Data) is not { } data)
        {
            return receipt.Data.GetRawText();
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{data.Paths.Count} paths{(data.Truncated ? "; more were not listed (narrow the pattern or give a folder as path)" : string.Empty)}\n");
        CoverageText.Append(text, data.Coverage);
        foreach (string path in data.Paths)
        {
            text.Append(path).Append('\n');
        }

        return text.ToString();
    }
}
