using System.Globalization;
using System.Text;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>repo</c> tool (design spec P4.4 contract 17; plan revision 49, design notes
/// E1 to E3): the workspace's git repository read through the pinned <c>git.exe</c>, in T1, with every git feature that
/// runs code or reaches the network turned off.
/// </summary>
internal sealed class RepoSpec : ToolSpec
{
    private const string Description =
        "Read the workspace's git repository: status, diff (of the working tree, or staged), log, show of one commit, or blame "
        + "of one file. Changes nothing, runs no hook or program, fetches nothing. rev is a commit's hex name, HEAD or HEAD~n.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["action"],
          "properties": {
            "action": { "type": "string", "enum": ["status", "diff", "log", "show", "blame"] },
            "path": { "type": "string", "minLength": 1, "maxLength": 400 },
            "staged": { "type": "boolean" },
            "max": { "type": "integer", "minimum": 1, "maximum": 200 },
            "rev": { "type": "string", "minLength": 1, "maxLength": 40 }
          }
        }
        """;

    public RepoSpec()
        : base(Describe(ToolNames.Repo, Description, InputSchema, ToolEffect.Read, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, []))
    {
    }

    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<RepoData>(receipt.Data) is not { } data)
        {
            return receipt.Data.GetRawText();
        }

        var text = new StringBuilder();
        text.Append(data switch
        {
            { TimedOut: true } => "git ran into its time limit and was stopped",
            { OutputLimit: true } => "git wrote more than 8 MiB and was stopped",
            { ExitCode: { } code } => string.Create(CultureInfo.InvariantCulture, $"git {data.Action}: exit code {code}"),
            _ => "git was stopped",
        }).Append('\n');

        // What matters in a diff or a log is how it starts, so the start is what is kept within the budget.
        string head = TextFile.Prefix(data.Head, Entry.ResultBudgetBytes - 512);
        text.Append(CultureInfo.InvariantCulture, $"output: {data.OutputBytes} bytes, sha256 {data.OutputSha256}");
        text.Append(TextFile.ByteCount(head) < data.OutputBytes ? "; only the start is shown" : string.Empty).Append('\n');
        return text.Append(head).ToString();
    }

    public override string RenderFailureDetail(ToolReceipt receipt) => ToolJson.ReadData<RepoData>(receipt.Data) is null ? string.Empty : Render(receipt);
}
