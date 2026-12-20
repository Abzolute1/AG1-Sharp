using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Execution;
using Ag1.ToolHost.Server;

namespace Ag1.ToolHost;

/// <summary>
/// What a tool host executable does, whichever tools it has: <c>--config &lt;base64&gt;</c>, then it opens the
/// workspace it was started for, proves it is the one that was granted, and serves tool calls over its standard
/// input and output until the Host closes them. <c>ag1s-toolhost</c> runs it with the seven tools; the build that
/// only the tests publish runs it with the probe-only tool of design spec §7.6 as well.
/// </summary>
internal static class ToolHostEntry
{
    private const int ExitUsage = 2;
    private const int ExitWorkspace = 4;

    /// <summary>Serves one Host until it closes the channel. Returns the process exit code.</summary>
    /// <param name="args">The command line.</param>
    /// <param name="name">The executable's name, for the usage line.</param>
    /// <param name="tools">The tools this executable has.</param>
    public static async Task<int> RunAsync(string[] args, string name, IReadOnlyList<ITool> tools)
    {
        if (args.Length != 2 || !string.Equals(args[0], ToolHostConfig.Option, StringComparison.Ordinal))
        {
            await Console.Error.WriteLineAsync($"usage: {name} --config <configuration>").ConfigureAwait(false);
            return ExitUsage;
        }

        try
        {
            await Console.Error.WriteLineAsync("ci-tools").ConfigureAwait(false);
            ToolHostConfig config = ToolHostConfig.FromArgument(args[1]);
            await Console.Error.WriteLineAsync("ci-config").ConfigureAwait(false);
            if (config.Contained && config.Tier != Domain.Containment.ContainmentTier.HostControl)
            {
                // Before any command starts: Node's piped children would hang in this container (2026-12-10). A tool host with the
                // user's full rights has no container, and its commands get nothing of this.
                Tools.NodeSandbox.InstallForCommands();
            }

            await Console.Error.WriteLineAsync("ci-sandbox").ConfigureAwait(false);
            var random = new CryptoRandomSource();
            using WorkspaceHandle workspace = WorkspaceHandle.Open(config.ToGrant(), random);
            await Console.Error.WriteLineAsync("ci-workspace").ConfigureAwait(false);
            var runner = new ToolRunner(workspace, config, TimeProvider.System, tools);
            await Console.Error.WriteLineAsync("ci-runner").ConfigureAwait(false);
            using var server = new ToolHostServer(Console.OpenStandardInput(), Console.OpenStandardOutput(), runner, random, TimeProvider.System, BuildId());
            await Console.Error.WriteLineAsync("ci-serve").ConfigureAwait(false);
            return await server.RunAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (FrameProtocolException malformed)
        {
            await Console.Error.WriteLineAsync("ci-malformed " + malformed.Message).ConfigureAwait(false);
            return ExitUsage;
        }
        catch (WorkspacePathException refused)
        {
            await Console.Error.WriteLineAsync("ci-refused " + refused.Message).ConfigureAwait(false);
            return ExitWorkspace;
        }
    }

    private static string BuildId() => typeof(ToolHostEntry).Assembly.GetName().Version?.ToString() ?? "0";
}
