using Ag1.Domain.Errors;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary><c>ls</c>: the entries of a directory, up to three levels deep (design spec P3.4 contract 8).</summary>
internal sealed class LsTool : ITool
{
    // What one entry costs in the rendered result beyond its name: the kind, the size and the line break.
    private const int EntryOverheadBytes = 24;
    private const int HeaderReserveBytes = 512;

    public string Name => ToolNames.Ls;

    public ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        LsArguments call = ToolJson.ReadArguments<LsArguments>(arguments.Span);
        var listing = new Listing(context.Workspace, context.ResultBudgetBytes - HeaderReserveBytes, cancellationToken);
        string? path = WorkspaceWalker.Normalize(call.Path);
        try
        {
            listing.Add(path, string.Empty, Math.Clamp(call.Depth ?? ToolLimits.LsDepth, 1, ToolLimits.LsMaxDepth));
        }
        catch (WorkspacePathException missing) when (missing.Code == ErrorCodes.PathNotFound && path is not null && listing.Entries.Count == 0)
        {
            // A folder that does not exist is an answer, not a failed call (2026-12-12): long runs counted every such ls as a failure.
            return ValueTask.FromResult(ToolOutcome.Read(new LsData(path, [], Truncated: false, Missing: true)));
        }

        return ValueTask.FromResult(ToolOutcome.Read(new LsData(path ?? string.Empty, listing.Entries, listing.Truncated, listing.Cut.Count == 0 ? null : listing.Cut)));
    }

    private sealed class Listing(WorkspaceHandle workspace, int budgetBytes, CancellationToken cancellationToken)
    {
        private int _bytes;
        private bool _full;

        public List<LsEntry> Entries { get; } = [];

        /// <summary>Whether entries exist that are not listed: the budget ran out, or a folder was cut.</summary>
        public bool Truncated => _full || Cut.Count > 0;

        /// <summary>The folders of which only the first entries could be read (audit T15).</summary>
        public List<string> Cut { get; } = [];

        public void Add(string? directory, string prefix, int levels)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<WorkspaceEntry> entries = workspace.List(directory, out bool cut);
            if (cut)
            {
                Cut.Add(directory ?? ".");
            }

            foreach (WorkspaceEntry entry in entries)
            {
                string name = prefix + entry.Name;
                _bytes += TextFile.ByteCount(name) + EntryOverheadBytes;
                if (_full || _bytes > budgetBytes)
                {
                    _full = true;
                    return;
                }

                Entries.Add(new LsEntry(name, entry.IsReparsePoint ? "link" : entry.IsDirectory ? "dir" : "file", entry.Length));
                if (entry.IsDirectory && !entry.IsReparsePoint && levels > 1)
                {
                    Add(directory is null ? entry.Name : directory + "/" + entry.Name, name + "/", levels - 1);
                }
            }
        }
    }
}
