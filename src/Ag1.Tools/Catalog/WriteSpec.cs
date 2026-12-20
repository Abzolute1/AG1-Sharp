using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.Tools.Catalog;

/// <summary>The <c>write</c> tool.</summary>
internal sealed class WriteSpec : ToolSpec
{
    private const string Description =
        "Create a file or replace its whole content (at most 8 MiB); use edit to change part of one. Leave expectedSha256 out: the "
        + "harness uses this session's last read or write of the file, or absent for a new file. If the file is in another state "
        + "nothing is written and its current sha256 is returned: read it again. Missing folders are created. A new file is UTF-8 exactly as given; an existing one keeps its "
        + "encoding (UTF-8 with or without BOM, UTF-16) and its line endings when all CRLF or all LF, so write line breaks as \\n.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["path", "content"],
          "properties": {
            "path": { "type": "string", "minLength": 1 },
            "content": { "type": "string" },
            "expectedSha256": { "type": "string", "minLength": 6, "maxLength": 64, "description": "64 hex digits, or the literal word absent when the file does not exist yet." }
          }
        }
        """;

    public WriteSpec()
        : base(Describe(ToolNames.Write, Description, InputSchema, ToolEffect.WriteWorkspace, ContainmentTier.Write, mutatesWorkspace: true, ToolLimits.SmallResultBytes, ChangingPhases, ["path"]))
    {
    }

    public override bool HasPreview => true;

    /// <inheritdoc />
    public override (string Name, bool Optional)? ForgivenPath => ("path", false);

    /// <inheritdoc />
    public override DurableState DurableStateOf(JsonElement arguments) => VerifierConfigStateOf(arguments, "path");

    public override string? Check(JsonElement arguments) =>
        CheckPath(arguments, "path")
        ?? (ExpectedDigest.TryParse(Text(arguments, "expectedSha256"), out _) ? null : "$/expectedSha256: expected the sha256 read returned for the file (64 lowercase hex digits), or the word absent for a new file");

    public override IReadOnlyList<ApprovalField> Describe(JsonElement arguments, ToolHostEnvironment environment, string? preview) =>
    [
        new ApprovalField("Path", Text(arguments, "path")!),
        new ApprovalField("Expected state", Text(arguments, "expectedSha256")!),
        preview is null ? new ApprovalField("Content", Text(arguments, "content")!) : new ApprovalField("Diff", preview),
    ];

    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<WriteData>(receipt.Data) is not { } data || receipt.Target is not { } target)
        {
            return receipt.Data.GetRawText();
        }

        string verb = data.Preview ? "would write"
            : receipt.Effect == EffectCertainty.None && target.Before is not null && target.Before == target.After ? "unchanged"
            : "wrote";
        string kept = (data.Encoding is null ? string.Empty : $", {data.Encoding} kept")
            + (data.WindowsLineEndings ? ", CRLF line endings kept" : string.Empty)
            + (data.Reencoded ? ", now UTF-8 (it was not UTF-8 or UTF-16 text)" : string.Empty);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{verb} {target.Path}: {data.Bytes} bytes{(data.Created ? ", new file" : string.Empty)}{kept}\nbefore: {ExpectedDigest.Format(target.Before)}\nafter: {ExpectedDigest.Format(target.After)}\n");
    }

    public override string RenderFailureDetail(ToolReceipt receipt)
    {
        string state = CurrentState(receipt);
        if (!string.Equals(receipt.Error?.Code, ErrorCodes.PathCasMismatch.Value, StringComparison.Ordinal) || receipt.Target is not { } target)
        {
            return state;
        }

        // The one step that works, and works on the next try (2026-12-11): the harness puts this session's newest read or write of the
        // file into the call, so a sha256 copied from this refusal is replaced, and only a read makes the file's current state the session's.
        return state + (target.Before is null
            ? $"Next: {target.Path} does not exist now; to create it, send the write again with expectedSha256 \"absent\".\n"
            : $"Next: read {target.Path} again (any part of it), then send the write in a later answer with expectedSha256 left out: the harness "
                + "then expects the sha256 that read returns. A sha256 written in the call is not used once this session has read or written the file.\n");
    }

    /// <summary>For a file tool that failed: the state the file is in, which is what the next attempt must expect.</summary>
    internal static string CurrentState(ToolReceipt receipt) =>
        receipt.Target is { } target ? $"current sha256 of {target.Path}: {ExpectedDigest.Format(target.Before)}\n" : string.Empty;
}
