using System.IO.Pipes;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The desktop talks only to its own Host (audit 2026-12-02, P2): a pipe served by another program is refused before anything is
/// written to it, and the shell says so; a Host that is the expected one is used. A Host that stops while starting says why (P4).
/// </summary>
public sealed class HostIdentityTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_pipe_served_by_another_program_is_refused_and_nothing_is_written_to_it()
    {
        string name = $"ag1s-test-impostor-{Environment.ProcessId}-{Path.GetRandomFileName()}";
        await using var impostor = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Task accepted = impostor.WaitForConnectionAsync(Ct);
        var connector = new PipeHostConnector(name, Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.GetTempPath(), launcher: null);
        await using var shell = new ShellViewModel(connector, new InlineUi(), "test-desktop");

        await shell.ConnectAsync(startHost: true, Ct);

        await accepted;
        Assert.Equal(ConnectionState.Failed, shell.State);
        Assert.Contains("nothing was sent", shell.Detail, StringComparison.Ordinal);
        Assert.Equal(0, await impostor.ReadAsync(new byte[64], Ct));
    }

    [Fact]
    public async Task The_expected_Host_is_connected_to()
    {
        // The bench's Host runs in this process: its image is the Host this connector expects, by the same rule as the app's.
        await using HostBench bench = await HostBench.StartAsync();
        var connector = new PipeHostConnector(bench.Options.PipeName, Environment.ProcessPath!, bench.Options.DataDirectory, launcher: null);
        await using var shell = new ShellViewModel(connector, new InlineUi(), "test-desktop");

        await shell.ConnectAsync(startHost: false, Ct);

        Assert.Equal(ConnectionState.Connected, shell.State);
    }

    [Fact]
    public async Task A_Host_that_stops_while_starting_is_shown_with_what_it_wrote()
    {
        string data = Directory.CreateTempSubdirectory("ag1s-desktop-start-").FullName;
        try
        {
            var launcher = new WritingLauncher(Path.Combine(HostEnvironment.LogDirectory(data), HostEnvironment.StartErrorFileName));
            var connector = new PipeHostConnector($"ag1s-test-absent-{Environment.ProcessId}-{Path.GetRandomFileName()}", Path.Combine(Environment.SystemDirectory, "whoami.exe"), data, launcher);
            await using var shell = new ShellViewModel(connector, new InlineUi(), "test-desktop");

            await shell.ConnectAsync(startHost: true, Ct);

            Assert.Equal(ConnectionState.HostNotRunning, shell.State);
            Assert.Contains("AG1-JRN-001: the journal is locked", shell.Detail, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }

    private sealed class WritingLauncher(string startError) : IHostLauncher
    {
        public bool Start()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(startError)!);
            File.WriteAllText(startError, "AG1-JRN-001: the journal is locked by another process.");
            return true;
        }
    }
}
