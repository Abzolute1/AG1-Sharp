using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.Tools.Catalog;

/// <summary>The <c>edit</c> tool.</summary>
internal sealed class EditSpec : ToolSpec
{
    // The description says what happens (2026-12-11): a file changed since the session's last read or write is edited when each old
    // text occurs once in it as it is now and no edit sets replaceAll. A sha256 written in the call counts only for a file the session
    // has neither read nor written (KnownStates), which is why it stays in the schema.
    private const string Description =
        "Replace text in a file. Each oldText must occur exactly once, whitespace included, unless replaceAll; edits apply in order, "
        + "each to the result of the one before. Leave expectedSha256 out: the harness uses this session's last read or write of the "
        + "file. If the file changed since, it is still edited unless an edit sets replaceAll. Write line breaks as \\n: each line keeps its ending (CRLF or "
        + "LF) and the file its encoding. If an oldText is not found nothing changes, and the nearest lines are returned.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["path", "edits"],
          "properties": {
            "path": { "type": "string", "minLength": 1 },
            "expectedSha256": { "type": "string", "minLength": 64, "maxLength": 64 },
            "edits": {
              "type": "array",
              "minItems": 1,
              "maxItems": 64,
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["oldText", "newText"],
                "properties": {
                  "oldText": { "type": "string", "minLength": 1 },
                  "newText": { "type": "string" },
                  "replaceAll": { "type": "boolean" }
                }
              }
            }
          }
        }
        """;

    public EditSpec()
        : base(Describe(ToolNames.Edit, Description, InputSchema, ToolEffect.WriteWorkspace, ContainmentTier.Write, mutatesWorkspace: true, ToolLimits.LargeResultBytes, ChangingPhases, ["path"]))
    {
    }

    public override bool HasPreview => true;

    /// <inheritdoc />
    public override (string Name, bool Optional)? ForgivenPath => ("path", false);

    /// <inheritdoc />
    public override DurableState DurableStateOf(JsonElement arguments) => VerifierConfigStateOf(arguments, "path");

    public override string? Check(JsonElement arguments) =>
        CheckPath(arguments, "path")
        ?? (Text(arguments, "expectedSha256") is not { } given
            ? "$/expectedSha256: this session has not read or written the file, so there is no sha256 to check it against; read it first"
            : ExpectedDigest.TryParse(given, out Sha256Digest? digest) && digest is not null
                ? null
                : "$/expectedSha256: expected the sha256 read returned for the file (64 lowercase hex digits)");

    public override IReadOnlyList<ApprovalField> Describe(JsonElement arguments, ToolHostEnvironment environment, string? preview)
    {
        var fields = new List<ApprovalField> { new("Path", Text(arguments, "path")!), new("Expected state", Text(arguments, "expectedSha256")!) };
        if (preview is not null)
        {
            fields.Add(new ApprovalField("Diff", preview));
            return fields;
        }

        int index = 0;
        foreach (JsonElement edit in arguments.GetProperty("edits").EnumerateArray())
        {
            string all = edit.TryGetProperty("replaceAll", out JsonElement replaceAll) && replaceAll.ValueKind == JsonValueKind.True ? ", every occurrence" : string.Empty;
            fields.Add(new ApprovalField(string.Create(CultureInfo.InvariantCulture, $"Edit {index}: replace{all}"), Text(edit, "oldText")!));
            fields.Add(new ApprovalField(string.Create(CultureInfo.InvariantCulture, $"Edit {index}: with"), Text(edit, "newText")!));
            index++;
        }

        return fields;
    }

    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<EditData>(receipt.Data) is not { } data || receipt.Target is not { } target)
        {
            return receipt.Data.GetRawText();
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{(data.Preview ? "would edit" : "edited")} {target.Path}: {data.Replacements} replacements, {data.Bytes} bytes\n");
        text.Append("before: ").Append(ExpectedDigest.Format(target.Before)).Append('\n').Append("after: ").Append(ExpectedDigest.Format(target.After)).Append('\n');
        if (string.Equals(data.Changed, EditData.Applied, StringComparison.Ordinal))
        {
            text.Append(CultureInfo.InvariantCulture, $"note: {target.Path} had changed since this session last read or wrote it; the edit was made where each old text occurs once. Other parts of the file may differ from what you remember: read it again before relying on them.\n");
        }

        text.Append(data.Diff);
        return text.Append(data.DiffTruncated ? "[the diff is cut here; the whole diff is stored with the result]\n" : string.Empty).ToString();
    }

    public override string RenderFailureDetail(ToolReceipt receipt)
    {
        var text = new StringBuilder(WriteSpec.CurrentState(receipt));
        EditData? data = ToolJson.ReadData<EditData>(receipt.Data);
        string path = receipt.Target?.Path ?? "the file";
        text.Append(Changed(data, path));
        if (data is { Candidates.Count: > 0 })
        {
            text.Append(CultureInfo.InvariantCulture, $"Places that equal the old text of edit {data.FailedEdit} when whitespace is ignored — copy the text exactly as it stands there:\n");
            foreach (EditCandidate candidate in data.Candidates)
            {
                text.Append(CultureInfo.InvariantCulture, $"line {candidate.Line}:\n{candidate.Text}\n");
            }
        }

        if (data?.Checks is { Count: > 0 } checks
            && (checks.Count > 1 || string.Equals(data.Changed, EditData.Edits, StringComparison.Ordinal) || checks.Any(static check => check.Nearest is not null || check.Differs is not null)))
        {
            text.Append(Checks(checks, data.FailedEdit));
        }

        if (string.Equals(receipt.Error?.Code, ErrorCodes.PathCasMismatch.Value, StringComparison.Ordinal) && !string.Equals(data?.Changed, EditData.Missing, StringComparison.Ordinal))
        {
            // The one step that always works (2026-12-11): a read makes the file's current state the session's newest.
            text.Append(string.Equals(data?.Changed, EditData.Edits, StringComparison.Ordinal)
                ? $"Next: send the call again with the edits that cannot apply corrected from the lines above, or read {path} again first.\n"
                : $"Next: read {path} again (any part of it), then send the edit in a later answer; it then expects the sha256 that read returns.\n");
        }

        return text.ToString();
    }

    /// <summary>
    /// For an edit of a file that changed since the session last saw it, what the harness did and why (2026-12-11). The state the call
    /// expected is the session's own last read or write of the file, which the harness puts in; a sha256 the model wrote is not used.
    /// </summary>
    private static string Changed(EditData? data, string path)
    {
        string expected = $"(the call expected {data?.Expected}: the state this session last read or wrote, or, only when it has neither read nor written the file, a sha256 written in the call)";
        return data?.Changed switch
        {
            EditData.Missing => $"{path} does not exist {expected}. Next: use ls on its folder, or find to locate it; create a file with write.\n",
            EditData.Edits => $"{path} changed since this session last read or wrote it {expected}. An edit of a changed file is made when each old text occurs exactly once in it as it is now; here not every one does:\n",
            EditData.ReplaceAll => $"{path} changed since this session last read or wrote it {expected}. An edit that sets replaceAll is made only in the file as this session last saw it, since it would change places the session has not seen.\n",
            EditData.Moved => $"{path} changed again after the dry run that was shown for this edit {expected}; nothing was changed.\n",
            _ => string.Empty,
        };
    }

    /// <summary>Each edit of a refused call: whether it would apply, and of each that would not, why, the nearest lines and what differs.</summary>
    private static string Checks(IReadOnlyList<EditCheck> checks, int failedEdit)
    {
        var text = new StringBuilder();
        foreach (EditCheck check in checks)
        {
            if (check.Problem is null)
            {
                text.Append(CultureInfo.InvariantCulture, $"edit {check.Edit}: would apply at line {check.Line}\n");
                continue;
            }

            text.Append(CultureInfo.InvariantCulture, $"edit {check.Edit}: cannot apply: {check.Problem}\n");
            if (check.Nearest is { } nearest)
            {
                text.Append(CultureInfo.InvariantCulture, $"  the lines of the file most like its old text, as they stand:\n{nearest}");
            }
            else if (check.Line == 0 && check.Problem.Contains("does not occur", StringComparison.Ordinal))
            {
                text.Append("  no line of the file resembles its first line\n");
            }

            if (check.Differs is { } differs)
            {
                text.Append("  what differs: ").Append(differs).Append('\n');
            }
        }

        if (failedEdit < 0 && checks.All(static check => check.Problem is null))
        {
            text.Append("Together they leave the file as it is: the change may already be made.\n");
        }
        else if (checks.Count > 1)
        {
            text.Append("Nothing was changed. Send the call again with the edits that cannot apply corrected; the others can stay as they are.\n");
        }

        return text.ToString();
    }
}
