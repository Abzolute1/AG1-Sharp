using Ag1.ToolHost.Tools;

namespace Ag1.ToolHost;

/// <summary><c>ag1s-toolhost --config &lt;base64&gt;</c>: the tool host with the seven tools of the build.</summary>
internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        await Console.Error.WriteLineAsync("ci-entry").ConfigureAwait(false);
        return await ToolHostEntry.RunAsync(args, "ag1s-toolhost", [.. ToolSet.All()]).ConfigureAwait(false);
    }
}
