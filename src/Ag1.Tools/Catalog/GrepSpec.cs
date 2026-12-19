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

/// <summary>The <c>grep</c> tool.</summary>
internal sealed class GrepSpec : ToolSpec
{
    private const string Description =
        "Search text files (UTF-8, or UTF-16 with a byte order mark) for lines matching a .NET regular expression, one line at a time. "
        + "output content (default) gives file:line: text, and context lines as file-line- text; files gives the matching files; count "
        + "the matching lines per file. What .gitignore, .ag1s/ignore and the built-in names (bin, obj, node_modules and the like) leave "
        + "out is skipped unless includeIgnored, .git always, and files not text or over 8 MiB. Lines are cut at 400 bytes; matching "
        + "one line may take at most 2 s.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["pattern"],
          "properties": {
            "pattern": { "type": "string", "minLength": 1, "maxLength": 4000 },
            "path": { "type": "string", "minLength": 1, "description": "A folder or file. Default: the root." },
            "glob": { "type": "string", "minLength": 1, "description": "Only files matching * ? ** {a,b}; without a / it matches names at any depth: *.cs, src/**/*.md, *.{cs,csproj}." },
            "ignoreCase": { "type": "boolean" },
            "maxMatches": { "type": "integer", "minimum": 1, "maximum": 500, "description": "Lines (files, for files and count) to stop after. Default 100." },
            "context": { "type": "integer", "minimum": 0, "maximum": 10, "description": "Lines before and after each match. Default 0." },
            "output": { "type": "string", "enum": ["content", "files", "count"] },
            "includeIgnored": { "type": "boolean" }
          }
        }
        """;

    public GrepSpec()
        : base(Describe(ToolNames.Grep, Description, InputSchema, ToolEffect.Read, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.ResultBytes, EveryWorkingPhase, ["path", "glob"]))
    {
    }

    /// <inheritdoc />
    public override (string Name, bool Optional)? ForgivenPath => ("path", true);

    public override string? Check(JsonElement arguments)
    {
        try
        {
            _ = LineMatcher.Create(Text(arguments, "pattern")!, ignoreCase: false);
            _ = Text(arguments, "glob") is { } glob ? GlobPattern.Parse(glob) : null;
        }
        catch (ToolException invalid)
        {
            return invalid.Message;
        }

        return CheckPath(arguments, "path");
    }

    /// <inheritdoc />
    public override ToolLevel? Level(ToolReceipt receipt) =>
        ToolJson.ReadData<GrepData>(receipt.Data) is { Truncated: false, Matches.Count: 0, Files: null or { Count: 0 } } ? new ToolLevel("notice", "No line matched.") : null;

    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<GrepData>(receipt.Data) is not { } data)
        {
            return receipt.Data.GetRawText();
        }

        bool listsFiles = data.Files is not null;
        var text = new StringBuilder();
        int found = listsFiles ? data.Files!.Count : data.Matches.Count(static match => !match.IsContext);
        string matched = listsFiles ? (found == 1 ? "file" : "files") : (found == 1 ? "line" : "lines");
        string searched = data.FilesSearched == 1 ? "file" : "files";
        text.Append(CultureInfo.InvariantCulture, $"{found} matching {matched}; {data.FilesSearched} {searched} searched");
        text.Append(data.FilesSkipped > 0 ? string.Create(CultureInfo.InvariantCulture, $"; {data.FilesSkipped} skipped (not text or too large)") : string.Empty);
        if (data.Truncated)
        {
            string limit = data.SizeLimited ? "result size" : listsFiles ? "file" : "match";
            text.Append(CultureInfo.InvariantCulture, $"; stopped at the {limit} limit");
            if (data.FirstOmittedFile is { } path)
            {
                if (data.FirstOmittedLine is { } line)
                {
                    text.Append(CultureInfo.InvariantCulture, $". First omitted match at {path}:{line}. Results for this file are incomplete. Include it when continuing the search.");
                }
                else
                {
                    text.Append(CultureInfo.InvariantCulture, $". First omitted file is {path}. Narrow the search to see more.");
                }
            }
            else
            {
                text.Append(" (narrow the pattern, the glob or the path)");
            }
        }

        text.Append('\n');
        CoverageText.Append(text, data.Coverage);
        if (listsFiles)
        {
            foreach (GrepFile file in data.Files!)
            {
                text.Append(string.Equals(data.Output, GrepData.CountOutput, StringComparison.Ordinal) ? string.Create(CultureInfo.InvariantCulture, $"{file.File}:{file.Count}\n") : file.File + "\n");
            }

            return text.ToString();
        }

        bool anyContext = data.Matches.Any(static match => match.IsContext);
        GrepMatch? previous = null;
        foreach (GrepMatch match in data.Matches)
        {
            // With context, a gap between two shown lines is marked as grep marks it.
            if (anyContext && previous is not null && (!string.Equals(previous.File, match.File, StringComparison.Ordinal) || previous.Line + 1 != match.Line))
            {
                text.Append("--\n");
            }

            char separator = match.IsContext ? '-' : ':';
            text.Append(CultureInfo.InvariantCulture, $"{match.File}{separator}{match.Line}{separator} {match.Text}\n");
            previous = match;
        }

        return text.ToString();
    }
}
