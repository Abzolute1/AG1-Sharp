using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Ipc;
using Ag1.Testing.Manifest;

namespace Ag1.Cli.Tests.Commands;

/// <summary><c>ag1s host logs</c> (audit 2026-12-02, P4): the last start error and the end of the log, read without a Host.</summary>
public sealed class HostLogsTests : IDisposable
{
    private readonly string _folder = TestManifest.CreateFolder("ag1s-cli-logs-");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => TestManifest.DeleteFolder(_folder);

    [Fact]
    public async Task The_start_error_and_the_last_lines_are_shown_cleaned_for_the_terminal()
    {
        await File.WriteAllTextAsync(Path.Combine(_folder, HostEnvironment.StartErrorFileName), "AG1-JRN-001: the journal is locked\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(_folder, "host.1.log"), "older 1\nolder 2\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(_folder, HostEnvironment.LogFileName), "line 1\nline 2 \u001b[31mred\u001b[0m\nline 3\n", Ct);
        var terminal = new ScriptedTerminal();

        int exit = await CliApp.RunAsync(Context(terminal, _folder), ["host", "logs", "--lines", "4"], Ct);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains("The Host's last start failed:\n  AG1-JRN-001: the journal is locked\n", terminal.Output, StringComparison.Ordinal);
        Assert.EndsWith(":\nolder 2\nline 1\n" + Clean("line 2 \u001b[31mred\u001b[0m") + "\nline 3\n", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', terminal.Output);
        Assert.DoesNotContain("older 1", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_log_it_says_so_and_fails()
    {
        var terminal = new ScriptedTerminal();

        int exit = await CliApp.RunAsync(Context(terminal, Path.Combine(_folder, "none")), ["host", "logs"], Ct);

        Assert.Equal(ExitCodes.Failure, exit);
        Assert.Contains("has written no log", Assert.Single(terminal.Errors), StringComparison.Ordinal);
    }

    private static CliContext Context(ScriptedTerminal terminal, string logs) =>
        new(terminal, new BenchConnector(pipeName: null), Offline: false, "9.9.9", TimeProvider.System, LogDirectory: logs);

    private static string Clean(string text) => Ag1.Cli.Terminal.Sanitizer.Clean(text);
}
