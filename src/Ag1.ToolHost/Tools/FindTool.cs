using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>find</c>: the files whose name or path matches a glob (design spec P3.4 contract 8). What the ignore rules
/// leave out is not searched unless the call says so (audit T6).
/// </summary>
internal sealed class FindTool : ITool
{
    private const int HeaderReserveBytes = 1_024;

    public string Name => ToolNames.Find;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        FindArguments call = ToolJson.ReadArguments<FindArguments>(arguments.Span);
        GlobPattern glob = GlobPattern.Parse(call.Glob);
        int most = Math.Clamp(call.MaxResults ?? ToolLimits.FindResults, 1, ToolLimits.FindMaxResults);
        var state = new WalkState();
        SearchIgnore? ignore = call.IncludeIgnored == true ? null : await SearchIgnore.ReadAsync(context.Workspace, state, cancellationToken).ConfigureAwait(false);
        var paths = new List<string>();
        int bytes = 0;
        bool more = false;
        foreach (WalkedFile file in WorkspaceWalker.Files(context.Workspace, call.Path, state, ignore, cancellationToken))
        {
            if (!glob.IsMatch(file.RelativePath))
            {
                continue;
            }

            bytes += TextFile.ByteCount(file.WorkspacePath) + 1;
            if (paths.Count == most || bytes > context.ResultBudgetBytes - HeaderReserveBytes)
            {
                more = true;
                break;
            }

            paths.Add(file.WorkspacePath);
        }

        return ToolOutcome.Read(new FindData(paths, more, state.Coverage()));
    }
}
