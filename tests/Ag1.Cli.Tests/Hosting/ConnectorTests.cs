using System.IO.Pipes;
using Ag1.Cli.Hosting;
using Ag1.Cli.Terminal;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Hosting;

namespace Ag1.Cli.Tests.Hosting;

/// <summary>How the client finds the Host, starts it when it must, and what the real console is to it.</summary>
public sealed class ConnectorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_running_Host_is_found_on_its_pipe()
    {
        // The bench's Host runs in this process, so this process's own image is the Host the pipe must be served by: the same
        // rule as the installed client's, with another expected file (audit 2026-12-02, P2).
        await using HostBench bench = await HostBench.StartAsync();
        var connector = new PipeConnector(bench.Options.PipeName, Environment.ProcessPath!);

        Stream? pipe = await connector.ConnectAsync(start: false, Ct);

        Assert.NotNull(pipe);
        await pipe.DisposeAsync();
    }

    [Fact]
    public async Task A_Host_that_another_program_serves_is_refused_before_anything_is_written()
    {
        // An impostor that created the pipe first: the client finds that the process serving it is not the Host it expects,
        // and closes the pipe without writing a byte (P2). Asking to start the Host changes nothing: the pipe is not free.
        string name = $"ag1s-test-impostor-{Environment.ProcessId}-{Path.GetRandomFileName()}";
        string expected = Path.Combine(Environment.SystemDirectory, "whoami.exe");
        foreach (bool start in new[] { false, true })
        {
            await using var impostor = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            Task accepted = impostor.WaitForConnectionAsync(Ct);
            var connector = new PipeConnector(name, expected);

            HostIdentityException refused = await Assert.ThrowsAsync<HostIdentityException>(() => connector.ConnectAsync(start, Ct));

            await accepted;
            byte[] received = new byte[64];
            Assert.Equal(0, await impostor.ReadAsync(received, Ct));
            Assert.Contains(Environment.ProcessPath!, refused.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("nothing was sent", refused.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_command_against_an_impostor_says_so_and_sends_nothing()
    {
        string name = $"ag1s-test-impostor-{Environment.ProcessId}-{Path.GetRandomFileName()}";
        await using var impostor = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Task accepted = impostor.WaitForConnectionAsync(Ct);
        var terminal = new ScriptedTerminal();
        var connector = new PipeConnector(name, Path.Combine(Environment.SystemDirectory, "whoami.exe"));

        int exit = await CliApp.RunAsync(new CliContext(terminal, connector, Offline: false, "9.9.9", TimeProvider.System), ["host", "status"], Ct);

        await accepted;
        Assert.Equal(ExitCodes.Failure, exit);
        Assert.Contains("nothing was sent", Assert.Single(terminal.Errors), StringComparison.Ordinal);
        Assert.Equal(0, await impostor.ReadAsync(new byte[64], Ct));
    }

    [Fact]
    public async Task Without_a_Host_there_is_nothing_to_connect_to_and_a_Host_that_is_not_installed_says_where_it_was_looked_for()
    {
        string missing = Path.Combine(Path.GetTempPath(), "no-such-directory", "ag1s-host.exe");
        var connector = new PipeConnector($"ag1s-test-absent-{Environment.ProcessId}", missing);

        Assert.Null(await connector.ConnectAsync(start: false, Ct));
        HostStartException failed = await Assert.ThrowsAsync<HostStartException>(() => connector.ConnectAsync(start: true, Ct));
        Assert.Contains(missing, failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Host_that_stops_while_starting_is_reported_with_what_it_wrote_and_without_the_full_wait()
    {
        // The Host writes why it stopped to logs\last-start-error.txt (P4); the client stops waiting as soon as it is there.
        string data = Directory.CreateTempSubdirectory("ag1s-start-error-").FullName;
        try
        {
            string host = Path.Combine(Environment.SystemDirectory, "whoami.exe");
            var pipe = new HostPipeClient($"ag1s-test-absent-{Environment.ProcessId}-{Path.GetRandomFileName()}", host, data);
            bool Start()
            {
                Directory.CreateDirectory(pipe.LogDirectory);
                File.WriteAllText(Path.Combine(pipe.LogDirectory, HostEnvironment.StartErrorFileName), "AG1-JRN-001: the journal is locked by another process.");
                return true;
            }

            long began = TimeProvider.System.GetTimestamp();
            HostStartException failed = await Assert.ThrowsAsync<HostStartException>(() => pipe.ConnectAsync(Start, TimeProvider.System, Ct));

            Assert.Contains("AG1-JRN-001: the journal is locked by another process.", failed.Message, StringComparison.Ordinal);
            Assert.True(TimeProvider.System.GetElapsedTime(began) < HostPipeClient.StartupLimit);
            Assert.Null(pipe.StartError(TimeProvider.System.GetUtcNow().AddMinutes(1)));
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }

    [Fact]
    public void The_Host_is_started_from_a_path_and_never_from_a_name()
    {
        // A program that exists, started the way the Host is: detached, with no handle of this process. It prints a name and ends.
        Assert.True(HostLauncher.Start(Path.Combine(Environment.SystemDirectory, "whoami.exe")));
        Assert.False(HostLauncher.Start("whoami.exe"));
        Assert.False(HostLauncher.Start(Path.Combine(Environment.SystemDirectory, "no-such-program.exe")));
    }

    [Fact]
    public void The_pipe_of_the_current_user_is_named_after_the_user_and_the_data_directory()
    {
        (string data, string pipe) = HostEnvironment.Locate("S-1-5-21-1-2-3-1001", @"C:\Users\someone\AppData\Local", dataDirectory: null);
        (string other, string otherPipe) = HostEnvironment.Locate("S-1-5-21-1-2-3-1001", @"C:\Users\someone\AppData\Local", @"D:\elsewhere\");

        Assert.Equal(@"C:\Users\someone\AppData\Local\AG1Sharp", data);
        Assert.Matches("^ag1s-host-[0-9a-f]{16}$", pipe);
        Assert.Equal(@"D:\elsewhere\", other);
        Assert.NotEqual(pipe, otherPipe, StringComparer.Ordinal);
        Assert.Equal(otherPipe, HostEnvironment.Locate("S-1-5-21-1-2-3-1001", "ignored", @"d:\ELSEWHERE").PipeName, StringComparer.Ordinal);
        Assert.NotEqual(pipe, HostEnvironment.Locate("S-1-5-21-1-2-3-1002", @"C:\Users\someone\AppData\Local", null).PipeName, StringComparer.Ordinal);
        Assert.NotNull(PipeConnector.ForCurrentUser());
    }

    [Fact]
    public async Task The_version_is_answered_before_anything_else_is_set_up()
    {
        Assert.Equal(ExitCodes.Success, await Program.Main(["--version"]));
    }

    [Fact]
    public void The_real_console_reports_what_it_is()
    {
        var console = new ConsoleTerminal();
        bool interrupted = false;

        using (console.OnInterrupt(() => interrupted = true))
        {
            console.Write(string.Empty);
        }

        Assert.Equal(!Console.IsInputRedirected && !Console.IsOutputRedirected, console.IsInteractive);
        Assert.InRange(console.Width, 40, 10_000);
        Assert.InRange(console.Height, 10, 10_000);
        Assert.False(interrupted);
    }
}
