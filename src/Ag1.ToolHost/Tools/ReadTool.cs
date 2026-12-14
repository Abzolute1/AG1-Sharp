using Ag1.Domain.Errors;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>read</c>: a range of numbered lines and the digest of the whole file, in one pass over a file of any size
/// (design spec P3.4 contract 8). The file is decoded in the encoding its byte order mark declares, UTF-8 without
/// one, and the result names it (audit T7).
/// </summary>
internal sealed class ReadTool : ITool
{
    public string Name => ToolNames.Read;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        ReadArguments call = ToolJson.ReadArguments<ReadArguments>(arguments.Span);
        FileStream file = context.Workspace.OpenRead(call.Path);
        (ReadData? data, string digest, long total) result;
        await using (file.ConfigureAwait(false))
        {
            result = await TextFileReader.ReadAsync(file, WorkspaceWalker.Normalize(call.Path)!, call.Offset ?? 1, call.Limit ?? ToolLimits.ReadLines, context.ResultBudgetBytes, cancellationToken).ConfigureAwait(false);
        }

        // A file that is not text: its digest is still what write asks for to replace it.
        return result.data is { } data
            ? ToolOutcome.Read(data)
            : throw new ToolException(ErrorCodes.FileNotText, $"'{WorkspaceWalker.Normalize(call.Path)}' is not a text file (it holds NUL characters; {result.total} bytes, sha256 {result.digest}); read shows only text. Use shell to inspect it.");
    }
}
