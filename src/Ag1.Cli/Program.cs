using Ag1.Cli.Hosting;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;
using Ag1.Hosting;

namespace Ag1.Cli;

/// <summary><c>ag1s</c>: the command-line client of AG1 Sharp.</summary>
internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        string build = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0";
        if (args is [CliApp.VersionOption])
        {
            // Answered before anything else is set up: this is what a script calls to see whether ag1s is there, and which build.
            await Console.Out.WriteLineAsync($"ag1s {BuildVersion.Describe(typeof(Program).Assembly)}").ConfigureAwait(false);
            return ExitCodes.Success;
        }

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22631))
        {
            await Console.Error.WriteLineAsync("ag1s: AG1 Sharp needs Windows 11 build 22631 or later.").ConfigureAwait(false);
            return ExitCodes.UnsupportedSystem;
        }

        bool offline = HostEnvironment.IsOffline(Environment.GetEnvironmentVariable(HostEnvironment.OfflineVariable));
        bool headlessOwner = HeadlessOwner(Environment.GetEnvironmentVariable, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        PipeConnector connector = PipeConnector.ForCurrentUser();
        var context = new CliContext(new ConsoleTerminal(), connector, offline, build, TimeProvider.System, LogDirectory: connector.LogDirectory, HeadlessOwner: headlessOwner);
        return await CliApp.RunAsync(context, args, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether the client asks for the owner role without an interactive console: <c>AG1S_DEV_HEADLESS_OWNER=1</c>, for AG1-dev's
    /// supervised runner, and only when the Host it reaches serves a data directory other than the user's own default one, where
    /// the Host itself would not honour it either.
    /// </summary>
    /// <param name="variable">Reads the process's environment.</param>
    /// <param name="localApplicationData">The user's local application data directory, which holds the default one.</param>
    internal static bool HeadlessOwner(Func<string, string?> variable, string localApplicationData) =>
        DevSwitch.InEnvironment(HostEnvironment.DevHeadlessOwnerVariable, variable, localApplicationData);
}
