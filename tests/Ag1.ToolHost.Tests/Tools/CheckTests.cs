using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// The tool host's <c>check</c> (design spec P4.4 contract 8; plan revision 40, C2 and C3): it runs a verifier's
/// program from the file the Host pinned, a command script through the pinned <c>cmd</c>, with the argument vector
/// quoted as the C runtime reads it, as <c>shell</c> runs a command; and it starts nothing when the command it derives
/// is not the one the action digest binds, when the program is not pinned, or when the file is not the one pinned.
/// </summary>
public sealed class CheckTests : IDisposable
{
    private static readonly string PowerShell = ToolBench.Interpreters.Single(static interpreter => interpreter.Shell is "powershell").Path;

    private readonly ToolBench _bench = new();

    public CheckTests()
    {
        _bench.Configured = [.. ToolBench.Interpreters, ToolBench.Identify("program:powershell.exe", PowerShell)];
    }

    public void Dispose() => _bench.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_verifier_runs_its_pinned_program_with_its_argument_vector_and_reports_as_shell_does()
    {
        _bench.Files.Write("a.txt", "x");

        ToolRun run = await _bench.RunAsync("check", Invocation("powershell.exe", "-NoProfile", "-Command", "Write-Output \"verified $(Get-Location)\"; exit 4"));

        ShellData data = run.Data<ShellData>();
        byte[] output = run.Streams[ToolStreams.Output];
        Assert.Equal((ToolStatus.Succeeded, 4, EffectCertainty.Committed), (run.Status, run.ExitCode, run.Receipt.Effect));
        Assert.Equal(("dotnet", 4, false, false), (data.Shell, data.ExitCode, data.TimedOut, data.OutputLimit));
        Assert.Contains("verified " + _bench.Files.Root, data.Tail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((output.Length, Convert.ToHexStringLower(Sha256Digest.Compute(output).ToArray())), ((int)data.OutputBytes, data.OutputSha256));
        Assert.StartsWith("exit code: 4\noutput: ", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_command_script_runs_through_the_pinned_cmd_and_gets_each_argument_whole()
    {
        string script = Path.Combine(_bench.Files.Outside, "verify.cmd");
        await File.WriteAllTextAsync(script, "@echo off\r\necho script [%~1] [%2]\r\nexit /b 3\r\n", Ct);
        _bench.Configured = [.. ToolBench.Interpreters, ToolBench.Identify("program:verify.cmd", script)];

        ToolRun run = await _bench.RunAsync("check", Invocation("verify.cmd", "one two", "a&b"));

        Assert.Equal((ToolStatus.Succeeded, 3), (run.Status, run.ExitCode));
        // The second argument arrives in its quotes, so the script's own echo keeps its ampersand as text.
        Assert.Contains("script [one two] [\"a&b\"]", run.Data<ShellData>().Tail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_check_whose_command_is_not_the_one_bound_starts_nothing()
    {
        string marker = Path.Combine(_bench.Files.Root, "ran.txt");
        string arguments = Invocation("powershell.exe", "-NoProfile", "-Command", $"Set-Content -LiteralPath '{marker}' -Value ran");
        byte[] canonical = CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(arguments));
        Sha256Digest bound = ToolBench.CommandDigestOf("check", canonical, 120_000, _bench.Configured)!.Value;

        // Bound with another time limit, or with no command digest at all.
        ToolRun other = await _bench.RunCallAsync(Call(canonical, ToolBench.CommandDigestOf("check", canonical, 60_000, _bench.Configured)), ContainmentTier.Write, Ct);
        ToolRun none = await _bench.RunCallAsync(Call(canonical, null), ContainmentTier.Write, Ct);

        Assert.NotEqual(bound, ToolBench.CommandDigestOf("check", canonical, 60_000, _bench.Configured));
        Assert.All([other, none], static run => Assert.Equal((ToolStatus.Failed, ErrorCodes.TicketDigestMismatch.Value), (run.Status, run.ErrorCode)));
        Assert.False(File.Exists(marker));
        Assert.Contains("nothing was started", other.Receipt.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_program_that_is_not_pinned_or_a_script_without_a_pinned_cmd_is_unavailable()
    {
        string script = Path.Combine(_bench.Files.Outside, "verify.cmd");
        await File.WriteAllTextAsync(script, "@exit /b 0\r\n", Ct);
        byte[] missing = CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(Invocation("cargo.exe", "test")));
        _bench.Configured = [ToolBench.Identify("program:verify.cmd", script)];
        byte[] scripted = CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(Invocation("verify.cmd")));

        ToolRun unpinned = await _bench.RunCallAsync(Call(missing, Sha256Digest.Compute("any"u8)), ContainmentTier.Write, Ct);
        ToolRun noCmd = await _bench.RunCallAsync(Call(scripted, Sha256Digest.Compute("any"u8)), ContainmentTier.Write, Ct);

        Assert.Equal((ToolStatus.Failed, ErrorCodes.VerifierUnavailable.Value), (unpinned.Status, unpinned.ErrorCode));
        Assert.Contains("cargo.exe is not pinned for this session", unpinned.Receipt.Error!.Message, StringComparison.Ordinal);
        Assert.Equal((ToolStatus.Failed, ErrorCodes.VerifierUnavailable.Value), (noCmd.Status, noCmd.ErrorCode));
        Assert.Contains("runs through cmd, which is not pinned", noCmd.Receipt.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pinned_file_that_is_not_the_one_pinned_is_refused()
    {
        string script = Path.Combine(_bench.Files.Outside, "verify.cmd");
        string marker = Path.Combine(_bench.Files.Outside, "ran.txt");
        await File.WriteAllTextAsync(script, $"@echo ran> \"{marker}\"\r\n", Ct);
        InterpreterIdentity pinned = ToolBench.Identify("program:verify.cmd", script);
        InterpreterIdentity cmd = ToolBench.Interpreters.Single(static interpreter => interpreter.Shell is "cmd");

        // The script was changed after it was pinned; and, apart, cmd is not the file that was pinned.
        await File.WriteAllTextAsync(script, $"@echo changed> \"{marker}\"\r\n", Ct);
        _bench.Configured = [cmd, pinned];
        ToolRun changed = await _bench.RunAsync("check", Invocation("verify.cmd"));
        _bench.Configured = [cmd with { Sha256 = Sha256Digest.Compute("other"u8) }, ToolBench.Identify("program:verify.cmd", script)];
        ToolRun otherCmd = await _bench.RunAsync("check", Invocation("verify.cmd"));

        Assert.All([changed, otherCmd], static run => Assert.Equal((ToolStatus.Failed, ErrorCodes.ExecutableRefused.Value), (run.Status, run.ErrorCode)));
        Assert.Contains("is not the file that was pinned for this session", changed.Receipt.Error!.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(marker));
    }

    private static string Quote(string text) => JsonSerializer.Serialize(text, StringJson.Default.String);

    private static string Invocation(string program, params string[] arguments) =>
        "{\"verifier\":\"dotnet\",\"kind\":\"test\",\"program\":" + Quote(program) + ",\"arguments\":[" + string.Join(',', arguments.Select(Quote)) + "]}";

    private static ToolExecuteBody Call(byte[] canonical, Sha256Digest? commandDigest) => new(
        new OperationId(1),
        new TicketId(2),
        "check",
        Convert.ToBase64String(canonical),
        ActionDigests.ComputeArgsDigest("check", canonical),
        Sha256Digest.Compute("action"u8),
        120_000,
        commandDigest);
}
