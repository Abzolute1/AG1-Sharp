using Ag1.ToolHost;
using Ag1.ToolHost.Tools;

namespace Ag1.EgressProbeHost;

/// <summary><c>ag1s-egressprobe --config &lt;base64&gt;</c>: the tool host of the build with <c>egress_probe</c> added.</summary>
internal static class Program
{
    public static Task<int> Main(string[] args) => ToolHostEntry.RunAsync(args, "ag1s-egressprobe", [.. ToolSet.All(), new EgressProbeTool()]);
}
