using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// Audit T15: a folder of more than 10,000 entries is read up to that many and the result says so, where it used to fail
/// the call; the listing a source revision takes still refuses it, as a revision must be complete.
/// </summary>
public sealed class LargeFolderTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public LargeFolderTests()
    {
        string big = Path.Combine(_bench.Files.Root, "big");
        Directory.CreateDirectory(big);
        for (int n = 0; n <= WorkspaceHandle.MaxListEntries; n++)
        {
            File.WriteAllBytes(Path.Combine(big, $"f{n:D5}.txt"), "needle\n"u8.ToArray());
        }
    }

    public void Dispose() => _bench.Dispose();

    [Fact]
    public void The_tools_state_the_limit_the_workspace_enforces() => Assert.Equal(WorkspaceHandle.MaxListEntries, ToolLimits.MaxListEntries);

    [Fact]
    public async Task Ls_find_and_grep_cut_a_huge_folder_and_say_so()
    {
        ToolRun ls = await _bench.RunAsync("ls", """{"path":"big"}""");
        ToolRun find = await _bench.RunAsync("find", """{"glob":"*.txt","maxResults":5}""");
        ToolRun grep = await _bench.RunAsync("grep", """{"pattern":"needle","output":"count","maxMatches":3}""");

        Assert.Equal((ToolStatus.Succeeded, true), (ls.Status, ls.Data<LsData>().Truncated));
        Assert.Equal(["big"], ls.Data<LsData>().CutFolders!, StringComparer.Ordinal);
        Assert.Contains("more than 10000 entries, only the first 10000 read: big\n", ls.Text, StringComparison.Ordinal);
        Assert.Equal(ToolStatus.Succeeded, find.Status);
        Assert.Equal(5, find.Data<FindData>().Paths.Count);
        Assert.Equal(ToolStatus.Succeeded, grep.Status);
        Assert.Contains("note: only the first 10000 entries of big were searched: give a path below them\n", grep.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_strict_listing_still_refuses_it()
    {
        IReadOnlyList<WorkspaceEntry> cut = _bench.Workspace.List("big", out bool truncated);
        WorkspacePathException refused = Assert.Throws<WorkspacePathException>(() => _bench.Workspace.List("big"));

        Assert.Equal((WorkspaceHandle.MaxListEntries, true), (cut.Count, truncated));
        Assert.Equal(cut.OrderBy(static entry => entry.Name, StringComparer.Ordinal).Select(static entry => entry.Name), cut.Select(static entry => entry.Name), StringComparer.Ordinal);
        Assert.Equal(ErrorCodes.PathLimitExceeded, refused.Code);
    }
}
