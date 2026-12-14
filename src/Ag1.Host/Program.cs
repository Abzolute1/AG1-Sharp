using System.Globalization;
using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.Logging;
using Ag1.Host.Pipes;
using Ag1.Security.Windows.Ipc;

namespace Ag1.Host;

/// <summary>
/// <c>ag1s-host</c>: serves the current user's AG1 Sharp clients until one of them stops it or it is
/// interrupted. It takes no arguments; where it keeps its data and whether it is offline come from the
/// environment (<c>AG1S_DATA_DIR</c>, <c>AG1S_OFFLINE</c>). <c>ag1s-host --egress-check &lt;url&gt;</c> instead makes
/// one request through the real egress path, for the owner to run by hand (design spec §7.6), and serves nothing.
/// </summary>
internal static class Program
{
    private const int ExitFailure = 1;
    private const int ExitUsage = 2;
    private const int ExitUnsupported = 3;

    public static async Task<int> Main(string[] args)
    {
        // The console helper of the owner check (revision 19, S-P3-43): started detached by the Host, it does nothing else.
        if (args.Length == 2 && string.Equals(args[0], InstalledClientVerifier.ConsoleCheckOption, StringComparison.Ordinal))
        {
            return int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out int pid) ? ConsoleWindowCheck.Run(pid) : ConsoleWindowCheck.NoConsole;
        }

        bool check = args.Length == 2 && string.Equals(args[0], EgressCheck.Option, StringComparison.Ordinal);
        if (args.Length != 0 && !check)
        {
            await Console.Error.WriteLineAsync("usage: ag1s-host   (no arguments; see AG1S_DATA_DIR and AG1S_OFFLINE)\n       ag1s-host --egress-check <url>   (one request by hand; no journal, no pipe)").ConfigureAwait(false);
            return ExitUsage;
        }

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22631))
        {
            await Console.Error.WriteLineAsync("AG1 Sharp needs Windows 11 build 22631 or later.").ConfigureAwait(false);
            return ExitUnsupported;
        }

        if (check)
        {
            return await new EgressCheck(new SystemResolver(), new TlsConnector()).RunAsync(args[1], Console.Out, CancellationToken.None).ConfigureAwait(false);
        }

        HostOptions options = HostOptions.FromEnvironment();
        var interrupted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal =>
        {
            signal.Cancel = true;
            interrupted.TrySetResult();
        });
        using PosixSignalRegistration terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => interrupted.TrySetResult());
        HostRuntime? runtime = null;
        try
        {
            using InstalledClientVerifier verifier = InstalledClientVerifier.For(options, Environment.ProcessPath ?? Path.Combine(options.InstallDirectory, "ag1s-host.exe"));
            runtime = await HostRuntime.StartAsync(options, verifier, TimeProvider.System, CancellationToken.None).ConfigureAwait(false);
            await using (runtime.ConfigureAwait(false))
            {
                await ServeAsync(runtime, verifier, options, interrupted.Task).ConfigureAwait(false);
            }

            return 0;
        }
        catch (Ag1Exception failed) when (runtime is null)
        {
            // The client that started this Host shows what it wrote, instead of waiting for a pipe that never comes (audit P4).
            StartError.Write(options.DataDirectory, $"{failed.Code.Value}: {failed.Message}", Redactor.Shared, TimeProvider.System);
            await Console.Error.WriteLineAsync($"ag1s-host: {failed.Code.Value}: {failed.Message}").ConfigureAwait(false);
            return ExitFailure;
        }
        catch (Exception failed) when (runtime is null && failed is not OutOfMemoryException)
        {
            // A defect, or a folder Windows refused: the type and the message say which, and the log holds the stack.
            StartError.Write(options.DataDirectory, $"{failed.GetType().Name}: {failed.Message}", Redactor.Shared, TimeProvider.System);
            await Console.Error.WriteLineAsync($"ag1s-host: {failed.GetType().Name}: {failed.Message}").ConfigureAwait(false);
            return ExitFailure;
        }
    }

    /// <summary>Serves until a client stops the Host or it is interrupted; what goes wrong unseen meanwhile is logged (P4).</summary>
    private static async Task ServeAsync(HostRuntime runtime, InstalledClientVerifier verifier, HostOptions options, Task interrupted)
    {
        HostLog log = runtime.Log;
        void Unobserved(object? sender, UnobservedTaskExceptionEventArgs failed) => log.Error("task", "a task failed and nobody looked", failed.Exception);
        void Unhandled(object? sender, UnhandledExceptionEventArgs failed) => log.Error("process", "the Host is ending on an unhandled exception", failed.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += Unobserved;
        AppDomain.CurrentDomain.UnhandledException += Unhandled;
        try
        {
            await Console.Error.WriteLineAsync($"ag1s-host {options.BuildId} is serving \\\\.\\pipe\\{options.PipeName}; its log is in {log.Directory}").ConfigureAwait(false);
            if (runtime.Journal is { State: { } state, Code: { } code } journal)
            {
                await Console.Error.WriteLineAsync($"ag1s-host: the journal is {state}: {code.Value}: {journal.Detail}").ConfigureAwait(false);
                log.Warn("journal", $"the journal is {state}: {code.Value}");
            }

            if (!verifier.HoldsInstalledClient)
            {
                await Console.Error.WriteLineAsync($"ag1s-host: no {HostEnvironment.CliExecutable} is installed beside the Host, so no client can be an owner").ConfigureAwait(false);
                log.Warn("start", $"no {HostEnvironment.CliExecutable} is installed beside the Host, so no client can be an owner");
            }

            await Task.WhenAny(runtime.Stopped, interrupted).ConfigureAwait(false);
            log.Info("stop", runtime.Stopped.IsCompleted ? "a client asked the Host to stop" : "the Host was interrupted");
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Unobserved;
            AppDomain.CurrentDomain.UnhandledException -= Unhandled;
        }
    }
}
