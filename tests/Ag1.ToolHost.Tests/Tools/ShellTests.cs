using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools;
using Ag1.Tools;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// Design spec AC-3.09, P3.4 contract 8: the shell tool as it behaves in any tier — exit code, merged output,
/// time limit, output limit, cancellation, and a receipt that accounts for everything the command wrote. That
/// the command is confined to its tier is shown by the tests that run the tool host inside one.
/// </summary>
public sealed class ShellTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_command_returns_its_exit_code_and_both_its_streams_in_one_output()
    {
        ToolRun run = await _bench.RunAsync("shell", """{"command":"Write-Output 'to out'; [Console]::Error.WriteLine('to err'); exit 3"}""");

        ShellData data = run.Data<ShellData>();
        byte[] output = run.Streams[ToolStreams.Output];
        Assert.Equal((ToolStatus.Succeeded, 3, EffectCertainty.Committed), (run.Status, run.ExitCode, run.Receipt.Effect));
        Assert.Equal(("powershell", 3, false, false), (data.Shell, data.ExitCode, data.TimedOut, data.OutputLimit));
        Assert.Contains("to out", data.Tail, StringComparison.Ordinal);
        Assert.Contains("to err", data.Tail, StringComparison.Ordinal);
        Assert.Equal((output.Length, ExpectedDigest.Hex(Sha256Digest.Compute(output))), ((int)data.OutputBytes, data.OutputSha256));
        Assert.Equal(data.Tail, Encoding.UTF8.GetString(output));
        Assert.StartsWith($"exit code: 3\noutput: {output.Length} bytes, sha256 {data.OutputSha256}\n", run.Text, StringComparison.Ordinal);
        Assert.Null(run.Receipt.Error);
    }

    [Fact]
    public async Task PowerShell_explains_a_wrapped_failure_and_cmd_preserves_the_batch_exit_code()
    {
        _bench.Files.Write("verify.cmd", "@echo off\r\necho QA-SENTINEL-483\r\nexit /b 7\r\n");
        ToolRun wrapped = await _bench.RunAsync("shell", """{"command":"cmd /c verify.cmd"}""");
        ToolRun direct = await _bench.RunAsync("shell", """{"shell":"cmd","command":"verify.cmd"}""");
        ToolRun echoed = await _bench.RunAsync("shell", """{"shell":"cmd","command":"verify.cmd & echo EXIT=%errorlevel%"}""");
        Assert.Contains("cmd can expand %ERRORLEVEL%", echoed.Text, StringComparison.Ordinal);
        Assert.Equal(1, wrapped.ExitCode);
        Assert.Contains("PowerShell process status", wrapped.Text, StringComparison.Ordinal);
        Assert.Contains("exit $LASTEXITCODE", wrapped.Text, StringComparison.Ordinal);
        Assert.Equal(7, direct.ExitCode);
        Assert.DoesNotContain("PowerShell process status", direct.Text, StringComparison.Ordinal);
        Assert.Contains("QA-SENTINEL-483", direct.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_command_interpreter_runs_the_command_verbatim_in_the_directory_asked_for()
    {
        _bench.Files.Write(Path.Combine("src", "app", "main.cs"), "code");

        ToolRun run = await _bench.RunAsync("shell", """{"command":"cd & echo \"quoted & kept\" & dir /b","shell":"cmd","cwd":"src/app"}""");

        ShellData data = run.Data<ShellData>();
        Assert.Equal((ToolStatus.Succeeded, 0, "cmd"), (run.Status, run.ExitCode, data.Shell));
        Assert.Contains(Path.Combine(_bench.Files.Root, "src", "app"), data.Tail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"quoted & kept\"", data.Tail, StringComparison.Ordinal);
        Assert.Contains("main.cs", data.Tail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_command_in_the_read_only_tier_claims_no_effect_and_one_in_the_write_tier_always_does()
    {
        ToolRun readOnly = await _bench.RunAsync("shell", """{"command":"exit /b 0","shell":"cmd"}""", ContainmentTier.ReadOnly);
        ToolRun write = await _bench.RunAsync("shell", """{"command":"exit /b 0","shell":"cmd"}""", ContainmentTier.Write);

        Assert.Equal((EffectCertainty.None, EffectCertainty.Committed), (readOnly.Receipt.Effect, write.Receipt.Effect));
        Assert.Equal((0L, ExpectedDigest.Hex(Sha256Digest.Compute([]))), (readOnly.Data<ShellData>().OutputBytes, readOnly.Data<ShellData>().OutputSha256));
        Assert.Empty(readOnly.Streams);
    }

    [Fact]
    public async Task A_contained_package_install_is_refused_immediately_with_a_network_receipt()
    {
        ToolRun run = await _bench.RunAsync("shell", """{"command":"npm install --no-audit"}""", ContainmentTier.Write);

        ShellData data = run.Data<ShellData>();
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolHostFailed.Value, EffectCertainty.None), (run.Status, run.ErrorCode, run.Receipt.Effect));
        Assert.Equal((0L, "network", false), (data.OutputBytes, data.Blocked, data.TimedOut));
        Assert.Contains("not started", data.Note, StringComparison.Ordinal);

        // Said to a model that is already in shell: what it cannot do here and what to do instead, never "use shell".
        Assert.Equal(ShellTool.NetworkMessage, data.Note);
        Assert.DoesNotContain("Use shell", data.Note, StringComparison.Ordinal);
        Assert.Contains("ask the user to run the command", data.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_parallel_dotnet_build_is_refused_immediately_with_a_pipe_receipt()
    {
        ToolRun run = await _bench.RunAsync("shell", """{"command":"dotnet build App.sln"}""", ContainmentTier.Write);

        ShellData data = run.Data<ShellData>();
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolHostFailed.Value, EffectCertainty.None), (run.Status, run.ErrorCode, run.Receipt.Effect));
        Assert.Equal((0L, "pipe", false), (data.OutputBytes, data.Blocked, data.TimedOut));
        Assert.Equal(ShellTool.ParallelDotnetBuildMessage, data.Note);
        Assert.Empty(run.Streams);
    }

    [Fact]
    public async Task A_contained_public_web_fetch_is_refused_before_a_PowerShell_wrapper_can_hide_its_network_failure()
    {
        ToolRun run = await _bench.RunAsync("shell", """{"command":"curl.exe -fsSL https://cdn.example.org/piece.svg -o public/pieces/wP.svg"}""", ContainmentTier.Write);

        ShellData data = run.Data<ShellData>();
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolHostFailed.Value, EffectCertainty.None), (run.Status, run.ErrorCode, run.Receipt.Effect));
        Assert.Equal((0L, "network", false), (data.OutputBytes, data.Blocked, data.TimedOut));
        Assert.Contains("not started", data.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Get-Process node | Stop-Process -Force")]
    [InlineData("taskkill /F /IM node.exe")]
    public async Task A_process_termination_command_is_refused_before_a_shell_starts(string command)
    {
        // The theory data has no JSON metacharacters; compose this literal input rather than use the
        // product's banned reflection-based JsonSerializer API in a test.
        ToolRun run = await _bench.RunAsync("shell", "{\"command\":\"" + command + "\"}");

        ShellData data = run.Data<ShellData>();
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ProcessControlRefused.Value, EffectCertainty.None), (run.Status, run.ErrorCode, run.Receipt.Effect));
        Assert.Equal((0L, "process-control", false), (data.OutputBytes, data.Blocked, data.TimedOut));
        Assert.Contains("job action stop", data.Note, StringComparison.Ordinal);
        Assert.Empty(run.Streams);
    }

    // Pure classification only. No command is submitted to a process.
    [Theory]
    [InlineData(@"Set-ItemProperty HKLM:\Software\Example -Name Test -Value 1")]
    [InlineData(@"Remove-Item 'C:\Windows' -Recurse")]
    [InlineData(@"Remove-Item 'C:\' -Recurse")]
    public void Machine_registry_and_protected_tree_checks_are_independent(string text) =>
        Assert.Contains("machine-wide", HostControlShellPolicy.Refusal(text), StringComparison.Ordinal);

    [Fact]
    public void Ordinary_project_cleanup_is_not_a_machine_operation() =>
        Assert.Null(HostControlShellPolicy.Refusal(@"Remove-Item .\out\old.tmp"));

    [Theory]
    [InlineData("Start-Process cmd.exe -Verb RunAs", "UAC")]
    [InlineData("cmdkey /list", "credential or secret store")]
    [InlineData("Clear-Disk -Number 0 -RemoveData", "machine-wide")]
    public async Task A_full_access_shell_keeps_the_elevation_secret_and_machine_wide_safety_guards(string command, string expected)
    {
        // The theory data has no JSON metacharacters. The guard runs before a host-control process is started.
        ToolRun run = await _bench.RunAsync("shell", "{\"command\":\"" + command + "\"}", ContainmentTier.HostControl);

        ShellData data = run.Data<ShellData>();
        Assert.Equal((ToolStatus.Failed, ErrorCodes.HostControlSafetyRefused.Value, EffectCertainty.None), (run.Status, run.ErrorCode, run.Receipt.Effect));
        Assert.Equal((0L, HostControlShellPolicy.Blocked, false), (data.OutputBytes, data.Blocked, data.TimedOut));
        Assert.Contains(expected, data.Note, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(run.Streams);
    }

    [Fact]
    public async Task A_command_that_runs_past_its_time_limit_is_stopped_and_the_receipt_keeps_what_it_wrote()
    {
        long started = TimeProvider.System.GetTimestamp();

        // cmd writes at once and then never ends; a contained PowerShell can take longer than the limit only to start
        // when every suite runs at once, and then had written nothing (seen in a full parallel run on 2026-11-18).
        ToolRun run = await _bench.RunAsync("shell", """{"command":"echo before the wait& for /l %i in (0,0,1) do @rem","shell":"cmd","timeoutMs":3000}""", timeoutMs: 3_000);

        ShellData data = run.Data<ShellData>();
        Assert.Equal((ToolStatus.TimedOut, (int?)null, ErrorCodes.ToolTimedOut.Value, ErrorClass.Capacity), (run.Status, run.ExitCode, run.ErrorCode, run.Receipt.Error!.Class));
        Assert.Equal((true, false, (int?)null), (data.TimedOut, data.OutputLimit, data.ExitCode));
        Assert.Contains("before the wait", data.Tail, StringComparison.Ordinal);
        Assert.InRange(TimeProvider.System.GetElapsedTime(started), TimeSpan.FromSeconds(2.9), TimeSpan.FromSeconds(30));
        // What was still running is named, from the command's job: the cmd that never ended.
        Assert.StartsWith("error: Capacity (AG1-TOL-005): The command ran longer than 3000 ms and was stopped; still running then: cmd.exe. A timeout does not identify its cause or show that a different access level would help.\nthe command ran into its time limit and was stopped\n", run.Text, StringComparison.Ordinal);
        Assert.Contains("A timeout does not identify its cause or show that a different access level would help.", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_programs_still_running_are_named_once_each_with_their_count_and_without_console_hosts()
    {
        Assert.Equal("; still running then: cmd.exe, node.exe (2)", ShellRun.StillRunning(["cmd.exe", "conhost.exe", "node.exe", "NODE.EXE"]));
        Assert.Equal(string.Empty, ShellRun.StillRunning(["conhost.exe"]));
        Assert.Equal(string.Empty, ShellRun.StillRunning([]));
        Assert.EndsWith("h.exe, and more", ShellRun.StillRunning([.. "abcdefghij".Select(static letter => letter + ".exe")]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cancelled_command_is_stopped_at_once_and_says_so()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        _bench.OnOutput = chunk =>
        {
            if (Encoding.UTF8.GetString(chunk.Data.Span).Contains("running", StringComparison.Ordinal))
            {
                cancel.Cancel();
            }
        };
        long started = TimeProvider.System.GetTimestamp();

        ToolRun run = await _bench.RunUntilAsync("shell", """{"command":"Write-Output 'running'; Start-Sleep -Seconds 120"}""", ContainmentTier.Write, 120_000, cancel.Token);

        Assert.Equal((ToolStatus.Cancelled, (int?)null, ErrorCodes.ToolCancelled.Value, ErrorClass.Cancelled), (run.Status, run.ExitCode, run.ErrorCode, run.Receipt.Error!.Class));
        Assert.Contains("running", run.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.InRange(TimeProvider.System.GetElapsedTime(started), TimeSpan.Zero, TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task A_command_that_writes_300_KB_runs_to_its_end_with_its_exit_code_and_sends_every_byte()
    {
        // 2026-12-11: a test run's long output is sent whole, for the Kernel to keep; the command is not stopped for it.
        ToolRun run = await _bench.RunAsync("shell", """{"command":"1..7000 | ForEach-Object { 'line {0:D5} of the test log, nothing to see here at all' -f $_ }; exit 3"}""");

        ShellData data = run.Data<ShellData>();
        byte[] output = run.Streams[ToolStreams.Output];
        string text = Encoding.UTF8.GetString(output);
        Assert.Equal((ToolStatus.Succeeded, 3, false, false), (run.Status, run.ExitCode, data.TimedOut, data.OutputLimit));
        Assert.True(output.Length > 300_000, $"{output.Length} bytes were sent");
        Assert.Equal((output.Length, ExpectedDigest.Hex(Sha256Digest.Compute(output))), ((int)data.OutputBytes, data.OutputSha256));
        Assert.StartsWith("line 00001 of the test log", text, StringComparison.Ordinal);
        Assert.EndsWith("line 07000 of the test log, nothing to see here at all\r\n", text, StringComparison.Ordinal);
        Assert.Equal(7000, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Null(data.Kept);
    }

    [Fact]
    public async Task Output_beyond_8_MiB_stops_the_command_with_output_limit_and_the_receipt_counts_all_that_was_read()
    {
        const string Command = "$block = 'x' * 1048576; foreach ($i in 1..10) { [Console]::Out.Write($block) }; Start-Sleep -Seconds 120";

        ToolRun run = await _bench.RunAsync("shell", "{\"command\":\"" + Command + "\"}");

        ShellData data = run.Data<ShellData>();
        StreamSummary sent = run.Receipt.FindStream(ToolStreams.Output)!;
        Assert.Equal((ToolStatus.OutputLimit, (int?)null, ErrorCodes.ToolOutputLimit.Value), (run.Status, run.ExitCode, run.ErrorCode));
        Assert.Equal((false, true), (data.TimedOut, data.OutputLimit));
        Assert.True(data.OutputBytes > ToolLimits.ShellOutputLimitBytes, $"{data.OutputBytes} bytes were read");
        Assert.InRange(sent.Bytes, ToolLimits.ShellOutputLimitBytes - ToolOutputChunk.MaxBytes, ToolLimits.ShellOutputLimitBytes);
        Assert.Equal(ToolLimits.ShellTailBytes, Encoding.UTF8.GetByteCount(data.Tail));
        Assert.True(Encoding.UTF8.GetByteCount(run.Text) <= 24 * 1024);
        Assert.Contains("only the end is shown", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_receipt_keeps_the_last_64_KiB_of_long_output_and_the_digest_of_all_of_it()
    {
        ToolRun run = await _bench.RunAsync("shell", """{"command":"foreach ($i in 1..3000) { Write-Output ('line {0:D5} ' -f $i + ('y' * 60)) }"}""");

        ShellData data = run.Data<ShellData>();
        byte[] output = run.Streams[ToolStreams.Output];
        Assert.Equal(ToolStatus.Succeeded, run.Status);
        Assert.True(output.Length > 200_000);
        Assert.Equal((output.Length, ExpectedDigest.Hex(Sha256Digest.Compute(output))), ((int)data.OutputBytes, data.OutputSha256));
        Assert.Equal(Encoding.UTF8.GetString(output.AsSpan(output.Length - ToolLimits.ShellTailBytes)), data.Tail);
        Assert.Contains("line 03000 ", run.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("line 00001 ", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Windows_PowerShell_redirection_writes_UTF_8_that_the_text_tools_read()
    {
        // Audit T7: without the bootstrap's default, 5.1 writes > and Out-File as UTF-16, which read showed as NUL-filled binary.
        ToolRun run = await _bench.RunAsync("shell", """{"command":"'héllo' > out.txt; 'more' >> out.txt; Get-Date | Out-File stamp.txt; 'x' | Out-File -Encoding ascii plain.txt"}""");

        Assert.Equal((ToolStatus.Succeeded, 0), (run.Status, run.ExitCode));
        Assert.Equal([0xEF, 0xBB, 0xBF, .. "héllo\r\nmore\r\n"u8], _bench.Bytes("out.txt"));
        Assert.Equal([0xEF, 0xBB, 0xBF], _bench.Bytes("stamp.txt")[..3]);
        Assert.Equal("x\r\n"u8.ToArray(), _bench.Bytes("plain.txt"));
        Assert.Equal("utf-8 with BOM", (await _bench.RunAsync("read", """{"path":"out.txt"}""")).Data<ReadData>().Encoding);
    }

    [Fact]
    public async Task A_call_for_PowerShell_7_where_it_is_not_pinned_says_what_to_use_instead()
    {
        _bench.Configured = [.. ToolBench.Interpreters.Where(static interpreter => !string.Equals(interpreter.Shell, "pwsh", StringComparison.Ordinal))];

        ToolRun run = await _bench.RunAsync("shell", """{"command":"Get-Date","shell":"pwsh"}""");

        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolArgumentsInvalid.Value), (run.Status, run.ErrorCode));
        Assert.Contains("PowerShell 7 (pwsh) is not installed on this machine", run.Text, StringComparison.Ordinal);
        Assert.Contains("use powershell (Windows PowerShell 5.1) or cmd", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_shell_that_is_not_pinned_or_is_not_the_file_that_was_pinned_is_not_started()
    {
        InterpreterIdentity cmd = ToolBench.Interpreters.Single(static interpreter => string.Equals(interpreter.Shell, "cmd", StringComparison.Ordinal));
        _bench.Configured = [cmd with { Sha256 = Sha256Digest.Compute("another file"u8) }];

        ToolRun changed = await _bench.RunAsync("shell", """{"command":"echo should not run > ran.txt","shell":"cmd"}""");
        ToolRun unavailable = await _bench.RunAsync("shell", """{"command":"Get-Date"}""");
        _bench.Configured = [cmd with { Path = Path.Combine(_bench.Files.Outside, "gone.exe") }];
        ToolRun missing = await _bench.RunAsync("shell", """{"command":"echo x","shell":"cmd"}""");

        // Revision 19 and 20 (S-P3-12): the same bytes are not enough; the file must be the one that was pinned.
        string[] otherIdentity = new string[3];
        InterpreterIdentity[] others = [cmd with { FileId = new string('0', 32) }, cmd with { VolumeSerial = cmd.VolumeSerial + 1 }, cmd with { Size = cmd.Size + 1 }];
        for (int at = 0; at < others.Length; at++)
        {
            _bench.Configured = [others[at]];
            otherIdentity[at] = (await _bench.RunAsync("shell", """{"command":"echo should not run > ran.txt","shell":"cmd"}""")).ErrorCode!;
        }

        Assert.Equal((ToolStatus.Failed, ErrorCodes.ExecutableRefused.Value, EffectCertainty.None), (changed.Status, changed.ErrorCode, changed.Receipt.Effect));
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolArgumentsInvalid.Value), (unavailable.Status, unavailable.ErrorCode));
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ExecutableNotFound.Value), (missing.Status, missing.ErrorCode));
        Assert.All(otherIdentity, static code => Assert.Equal(ErrorCodes.ExecutableRefused.Value, code));
        Assert.False(File.Exists(Path.Combine(_bench.Files.Root, "ran.txt")));
    }

    [Fact]
    public async Task A_command_whose_binding_is_not_the_one_approved_is_not_started()
    {
        // Plan revision 30 (B-P3-01, S-P3-13): another command line, interpreter or time limit than the one bound, or
        // none bound at all, and nothing is started.
        byte[] arguments = Domain.Canonical.CanonicalJson.Canonicalize("{\"command\":\"echo ran > ran.txt\",\"shell\":\"cmd\"}"u8);
        Sha256Digest argsDigest = Domain.Authority.ActionDigests.ComputeArgsDigest("shell", arguments);
        Sha256Digest bound = ToolBench.CommandDigestOf("shell", arguments, 60_000, _bench.Configured)!.Value;
        ToolExecuteBody Call(Sha256Digest? commandDigest, int timeoutMs) =>
            new(new OperationId(1), new TicketId(2), "shell", Convert.ToBase64String(arguments), argsDigest, Sha256Digest.Compute("a"u8), timeoutMs, commandDigest);

        ToolRun other = await _bench.RunCallAsync(Call(Sha256Digest.Compute("another command"u8), 60_000), ContainmentTier.Write, Ct);
        ToolRun none = await _bench.RunCallAsync(Call(null, 60_000), ContainmentTier.Write, Ct);
        ToolRun longer = await _bench.RunCallAsync(Call(bound, 120_000), ContainmentTier.Write, Ct);
        bool ranBefore = File.Exists(Path.Combine(_bench.Files.Root, "ran.txt"));
        ToolRun approved = await _bench.RunCallAsync(Call(bound, 60_000), ContainmentTier.Write, Ct);

        Assert.All(
            [other, none, longer],
            static run => Assert.Equal((ToolStatus.Failed, ErrorCodes.TicketDigestMismatch.Value, EffectCertainty.None), (run.Status, run.ErrorCode, run.Receipt.Effect)));
        Assert.False(ranBefore);
        Assert.Equal((ToolStatus.Succeeded, 0), (approved.Status, approved.ExitCode));
        Assert.True(File.Exists(Path.Combine(_bench.Files.Root, "ran.txt")));
    }

    [Fact]
    public async Task Arguments_that_do_not_hash_to_their_digest_and_a_tool_that_does_not_exist_are_refused_before_anything_runs()
    {
        byte[] arguments = "{\"command\":\"echo ran > ran.txt\",\"shell\":\"cmd\"}"u8.ToArray();
        var forged = new ToolExecuteBody(new OperationId(1), new TicketId(2), "shell", Convert.ToBase64String(arguments), Sha256Digest.Compute("other bytes"u8), Sha256Digest.Compute("a"u8), 60_000);

        ToolRun mismatch = await _bench.RunCallAsync(forged, ContainmentTier.Write, Ct);
        ToolRun unknown = await _bench.RunAsync("format_disk", "{}");
        ToolRun malformed = await _bench.RunAsync("shell", """{"command":"echo x","elevate":true}""");

        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolArgumentsInvalid.Value), (mismatch.Status, mismatch.ErrorCode));
        Assert.Contains("do not hash to the digest", mismatch.Receipt.Error!.Message, StringComparison.Ordinal);
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolUnknown.Value), (unknown.Status, unknown.ErrorCode));
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolArgumentsInvalid.Value), (malformed.Status, malformed.ErrorCode));
        Assert.False(File.Exists(Path.Combine(_bench.Files.Root, "ran.txt")));
    }
}
