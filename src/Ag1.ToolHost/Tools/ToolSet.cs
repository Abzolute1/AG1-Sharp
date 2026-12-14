using Ag1.ToolHost.Execution;
using Ag1.ToolHost.Tools.Web;

namespace Ag1.ToolHost.Tools;

/// <summary>The tools a tool host runs.</summary>
internal static class ToolSet
{
    /// <summary>One instance of each of the seven tools, and the internal <c>digest</c> (plan revision 36).</summary>
    public static IReadOnlyList<ITool> All() =>
        [new ReadTool(), new LsTool(), new GrepTool(), new FindTool(), new WriteTool(), new EditTool(), new ShellTool(), new DigestTool(), new IdentityTool(), new RepoTool(), new RestoreTool(), new JobTool(), new SourceContextTool(), new DetectTool(), new CheckTool(), new WebSearchTool(), new WebFetchTool(), new WebDownloadTool(), new GitWire.GitWireTool()];
}
