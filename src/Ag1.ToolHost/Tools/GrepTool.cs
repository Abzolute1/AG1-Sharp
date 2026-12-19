using Ag1.Domain.Errors;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>grep</c>: the lines of the workspace's text files that match a regular expression (design spec P3.4
/// contract 8), with lines of context around them, or only the files that match, or how many lines match in each
/// (audit T12). What the ignore rules leave out is not searched unless the call says so (audit T6). Implemented here;
/// there is no external search program.
/// </summary>
internal sealed class GrepTool : ITool
{
    private const int HeaderReserveBytes = 1_024;
    private const int MaxLineBytes = 400;

    public string Name => ToolNames.Grep;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        GrepArguments call = ToolJson.ReadArguments<GrepArguments>(arguments.Span);
        string output = call.Output ?? GrepData.ContentOutput;
        var search = new Search(
            context.Workspace,
            LineMatcher.Create(call.Pattern, call.IgnoreCase == true),
            output,
            Math.Clamp(call.Context ?? 0, 0, ToolLimits.GrepMaxContext),
            Math.Clamp(call.MaxMatches ?? ToolLimits.GrepMatches, 1, ToolLimits.GrepMaxMatches),
            context.ResultBudgetBytes - HeaderReserveBytes);
        GlobPattern? glob = call.Glob is null ? null : GlobPattern.Parse(call.Glob);
        var state = new WalkState();
        SearchIgnore? ignore = call.IncludeIgnored == true ? null : await SearchIgnore.ReadAsync(context.Workspace, state, cancellationToken).ConfigureAwait(false);
        foreach (WalkedFile file in Candidates(context.Workspace, call.Path, state, ignore, cancellationToken))
        {
            if (search.Full)
            {
                break;
            }

            if (glob is null || glob.IsMatch(file.RelativePath))
            {
                search.Add(file);
            }
        }

        return ToolOutcome.Read(new GrepData(search.Matches, search.FilesSearched, search.FilesSkipped, search.Full, output, string.Equals(output, GrepData.ContentOutput, StringComparison.Ordinal) ? null : search.Files, state.Coverage())
        {
            FirstOmittedFile = search.FirstOmittedFile,
            FirstOmittedLine = search.FirstOmittedLine,
            SizeLimited = search.SizeLimited,
        });
    }

    /// <summary>The files to search: the one file the path names, or every file below the directory it names.</summary>
    private static IEnumerable<WalkedFile> Candidates(WorkspaceHandle workspace, string? path, WalkState state, SearchIgnore? ignore, CancellationToken cancellationToken)
    {
        if (path is not null && WorkspaceWalker.Find(workspace, path) is { IsDirectory: false, IsReparsePoint: false } file)
        {
            string normal = WorkspaceWalker.Normalize(path)!;
            return [new WalkedFile(normal[(normal.LastIndexOf('/') + 1)..], normal, file)];
        }

        return WorkspaceWalker.Files(workspace, path, state, ignore, cancellationToken);
    }

    private sealed class Search(WorkspaceHandle workspace, LineMatcher matcher, string output, int context, int most, int budgetBytes)
    {
        private int _bytes;
        private int _matched;

        public List<GrepMatch> Matches { get; } = [];

        public List<GrepFile> Files { get; } = [];

        public int FilesSearched { get; private set; }

        public int FilesSkipped { get; private set; }

        /// <summary>Whether a result was found that no longer fits: the search is over and incomplete.</summary>
        public bool Full { get; private set; }

        public string? FirstOmittedFile { get; private set; }

        public int? FirstOmittedLine { get; private set; }

        public bool SizeLimited { get; private set; }

        private void Omitted(string path, int? line)
        {
            // Keep even a very deep path from consuming the result's header or displacing matches.
            if (TextFile.ByteCount(path) <= HeaderReserveBytes / 4)
            {
                FirstOmittedFile = path;
                FirstOmittedLine = line;
            }
        }

        public void Add(WalkedFile file)
        {
            if (ReadText(file) is not { } text)
            {
                FilesSkipped++;
                return;
            }

            FilesSearched++;
            if (string.Equals(output, GrepData.ContentOutput, StringComparison.Ordinal))
            {
                AddLines(file.WorkspacePath, text);
                return;
            }

            // A file's search for the output files ends at its first match.
            bool onlyOne = string.Equals(output, GrepData.FilesOutput, StringComparison.Ordinal);
            int count = 0;
            foreach (string line in TextFile.Lines(text))
            {
                if (matcher.IsMatch(line) && ++count == 1 && onlyOne)
                {
                    break;
                }
            }

            if (count > 0 && Fits(TextFile.ByteCount(file.WorkspacePath) + 16, Files.Count))
            {
                Files.Add(new GrepFile(file.WorkspacePath, onlyOne ? 0 : count));
            }
            else if (count > 0)
            {
                Omitted(file.WorkspacePath, null);
            }
        }

        /// <summary>The matching lines of one file, each with up to <c>context</c> lines before and after it.</summary>
        private void AddLines(string path, string text)
        {
            var before = new Queue<(int Number, string Line)>(context + 1);
            int after = 0;
            int number = 0;
            foreach (string line in TextFile.Lines(text))
            {
                number++;
                if (matcher.IsMatch(line))
                {
                    if (_matched == most)
                    {
                        Full = true;
                        Omitted(path, number);
                        return;
                    }

                    while (before.TryDequeue(out (int Number, string Line) earlier))
                    {
                        if (!Show(path, earlier.Number, earlier.Line, isContext: true))
                        {
                            Omitted(path, number);
                            return;
                        }
                    }

                    if (!Show(path, number, line, isContext: false))
                    {
                        Omitted(path, number);
                        return;
                    }

                    _matched++;
                    after = context;
                }
                else if (after > 0)
                {
                    after--;
                    if (!Show(path, number, line, isContext: true))
                    {
                        return;
                    }
                }
                else if (context > 0)
                {
                    before.Enqueue((number, line));
                    if (before.Count > context)
                    {
                        _ = before.Dequeue();
                    }
                }
            }
        }

        /// <summary>Adds one line when it fits the budget; false, and the search full, when it does not.</summary>
        private bool Show(string path, int number, string line, bool isContext)
        {
            string shown = TextFile.Prefix(line, MaxLineBytes);
            if (!Fits(TextFile.ByteCount(path) + TextFile.ByteCount(shown) + 16, int.MinValue))
            {
                return false;
            }

            Matches.Add(new GrepMatch(path, number, shown, isContext));
            return true;
        }

        /// <summary>Whether a result of <paramref name="size"/> bytes fits, the <paramref name="count"/> before it being under the limit.</summary>
        private bool Fits(int size, int count)
        {
            _bytes += size;
            if (count == most || _bytes > budgetBytes)
            {
                Full = true;
                SizeLimited = count != most;
                return false;
            }

            return true;
        }

        /// <summary>The file as text in the encoding its byte order mark declares; null when it is too large, not text, or gone since it was listed.</summary>
        private string? ReadText(WalkedFile file)
        {
            if (file.Entry.Length > WorkspaceHandle.MaxReadBytes)
            {
                return null;
            }

            try
            {
                byte[] content = workspace.ReadAllBytes(file.WorkspacePath);
                return TextFile.LooksBinary(content) ? null : TextFile.DecodeForDisplay(content);
            }
            catch (WorkspacePathException)
            {
                return null;
            }
        }
    }
}
