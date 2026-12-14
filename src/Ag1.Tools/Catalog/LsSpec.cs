using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Tools.Data;

namespace Ag1.Tools.Catalog;

/// <summary>The <c>ls</c> tool.</summary>
internal sealed class LsSpec : ToolSpec
{
    private const string Description =
        "List a folder in name order: each entry's name, kind (file, dir or link) and a file's size in bytes, ignored entries "
        + "included; links are not followed. A listing over 24 KiB, or a folder of over 10,000 entries, is cut and says so.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "properties": {
            "path": { "type": "string", "minLength": 1, "description": "Default: the root." },
            "depth": { "type": "integer", "minimum": 1, "maximum": 3, "description": "Levels to list. Default 1." }
          }
        }
        """;

    public LsSpec()
        : base(Describe(ToolNames.Ls, Description, InputSchema, ToolEffect.Read, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.ResultBytes, EveryWorkingPhase, ["path"]))
    {
    }

    /// <inheritdoc />
    public override (string Name, bool Optional)? ForgivenPath => ("path", true);

    public override string? Check(JsonElement arguments) => CheckPath(arguments, "path");

    /// <inheritdoc />
    public override ToolLevel? Level(ToolReceipt receipt) => ToolJson.ReadData<LsData>(receipt.Data) switch
    {
        { Missing: true } => new ToolLevel("notice", "The folder does not exist."),
        { Entries.Count: 0, Truncated: false } => new ToolLevel("notice", "The folder is empty."),
        _ => null,
    };

    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<LsData>(receipt.Data) is not { } data)
        {
            return receipt.Data.GetRawText();
        }

        if (data.Missing)
        {
            return $"{data.Path}: does not exist; nothing was listed. List its parent folder to see what is there.\n";
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{(data.Path.Length == 0 ? "(workspace root)" : data.Path)}: {data.Entries.Count} entries{(data.Truncated ? "; more were not listed (list a subfolder, or use find with a pattern)" : string.Empty)}\n");
        if (data.CutFolders is { Count: > 0 } cut)
        {
            text.Append(CultureInfo.InvariantCulture, $"more than {ToolLimits.MaxListEntries} entries, only the first {ToolLimits.MaxListEntries} read: {string.Join(", ", cut)}\n");
        }
        foreach (LsEntry entry in data.Entries)
        {
            text.Append(entry.Kind switch
            {
                "dir" => $"dir   {entry.Name}/",
                "file" => string.Create(CultureInfo.InvariantCulture, $"file  {entry.Name}  {entry.Size}"),
                _ => $"{entry.Kind,-5} {entry.Name}",
            }).Append('\n');
        }

        return text.ToString();
    }
}
