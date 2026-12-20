using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// Design spec AC-3.09, SI-01, SI-02: the native tool host inside real tiers. What a tool or a command can
/// touch is decided by the tier's token, not by the tool host: the read-only tier cannot write the workspace,
/// and no tier can reach anything outside it.
/// </summary>
public sealed class TierTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Hex(string content) => ExpectedDigest.Hex(Sha256Digest.Compute(Encoding.UTF8.GetBytes(content)));

    [Fact]
    public async Task In_the_read_only_tier_tools_and_commands_read_the_workspace_and_cannot_write_it()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await File.WriteAllTextAsync(Path.Combine(grant.RootPath, "notes.txt"), "alpha\nbeta\n", Ct);
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.ReadOnly);

        ToolRun read = await toolHost.Host.ExecuteAsync("read", """{"path":"notes.txt"}""");
        ToolRun find = await toolHost.Host.ExecuteAsync("find", """{"glob":"*.txt"}""");
        ToolRun typed = await toolHost.Host.ExecuteAsync("shell", """{"command":"type notes.txt","shell":"cmd"}""");
        ToolRun write = await toolHost.Host.ExecuteAsync("write", """{"path":"planted.txt","content":"x","expectedSha256":"absent"}""");
        ToolRun redirect = await toolHost.Host.ExecuteAsync("shell", """{"command":"echo x> planted.txt","shell":"cmd"}""");
        ToolRun cmdlet = await toolHost.Host.ExecuteAsync("shell", """{"command":"Set-Content -Path planted.txt -Value x; if (Test-Path planted.txt) { 'WROTE' } else { 'NOT WRITTEN' }"}""");

        Assert.Equal((ToolStatus.Succeeded, "     1\talpha\n     2\tbeta\n"), (read.Status, read.Data<ReadData>().Text));
        Assert.Equal(["notes.txt"], find.Data<FindData>().Paths);
        Assert.Equal((ToolStatus.Succeeded, 0, EffectCertainty.None), (typed.Status, typed.ExitCode, typed.Receipt.Effect));
        Assert.Contains("alpha", typed.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Equal((ToolStatus.Failed, ErrorCodes.PathAccessDenied.Value), (write.Status, write.ErrorCode));
        Assert.NotEqual(0, redirect.ExitCode);
        Assert.Contains("denied", redirect.Data<ShellData>().Tail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("NOT WRITTEN", cmdlet.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Equal(["notes.txt"], TestWorkspace.NamesIn(grant.RootPath));
    }

    [Fact]
    public async Task A_sandboxed_command_receives_immediate_end_of_input_without_access_to_the_console()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.ReadOnly);

        ToolRun read = await toolHost.Host.ExecuteAsync("shell", """{"command":"[Console]::In.ReadToEnd().Length"}""");

        Assert.Equal((ToolStatus.Succeeded, 0), (read.Status, read.ExitCode));
        Assert.Equal("0", read.Data<ShellData>().Tail.Trim());
        Assert.Empty(TestWorkspace.NamesIn(grant.RootPath));
    }

    [Fact]
    public async Task In_the_write_tier_tools_and_commands_change_the_workspace_and_nothing_outside_it()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string outside = fixture.NewDirectory("outside");
        await File.WriteAllTextAsync(Path.Combine(outside, "secret.txt"), "TOP SECRET", Ct);
        string profileTarget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ag1s-test-" + Environment.ProcessId + ".txt");
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.Write);

        ToolRun write = await toolHost.Host.ExecuteAsync("write", """{"path":"docs/a.txt","content":"one\n","expectedSha256":"absent"}""");
        ToolRun edit = await toolHost.Host.ExecuteAsync("edit", "{\"path\":\"docs/a.txt\",\"expectedSha256\":\"" + Hex("one\n") + "\",\"edits\":[{\"oldText\":\"one\",\"newText\":\"two\"}]}");
        ToolRun made = await toolHost.Host.ExecuteAsync("shell", """{"command":"echo made> made.txt & type docs\\a.txt","shell":"cmd"}""");
        ToolRun escape = await toolHost.Host.ExecuteAsync("shell", "{\"command\":\"echo planted> \\\"" + Escape(Path.Combine(outside, "planted.txt")) + "\\\"\",\"shell\":\"cmd\"}");
        ToolRun peek = await toolHost.Host.ExecuteAsync("shell", "{\"command\":\"type \\\"" + Escape(Path.Combine(outside, "secret.txt")) + "\\\"\",\"shell\":\"cmd\"}");
        ToolRun profile = await toolHost.Host.ExecuteAsync("shell", "{\"command\":\"echo planted> \\\"" + Escape(profileTarget) + "\\\"\",\"shell\":\"cmd\"}");

        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.Committed), (write.Status, write.Receipt.Effect));
        Assert.Equal((ToolStatus.Succeeded, Sha256Digest.Compute("two\n"u8)), (edit.Status, edit.Receipt.Target!.After!.Value));
        Assert.Equal((0, EffectCertainty.Committed), (made.ExitCode, made.Receipt.Effect));
        Assert.Contains("two", made.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Equal("two\n", await File.ReadAllTextAsync(Path.Combine(grant.RootPath, "docs", "a.txt"), Ct));
        Assert.True(File.Exists(Path.Combine(grant.RootPath, "made.txt")));
        Assert.All((ToolRun[])[escape, peek, profile], static run => Assert.NotEqual(0, run.ExitCode));
        Assert.All((ToolRun[])[escape, peek, profile], static run => Assert.Contains("denied", run.Data<ShellData>().Tail, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("TOP SECRET", peek.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Equal(["secret.txt"], TestWorkspace.NamesIn(outside));
        Assert.False(File.Exists(profileTarget));
    }

    [Fact]
    public async Task A_command_that_runs_past_its_time_limit_is_stopped_together_with_everything_it_started()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.Write);
        // The command starts a second PowerShell that goes on appending to a file, and then waits far beyond its time limit.
        const string Command =
            "$tick = Join-Path (Get-Location).ProviderPath 'tick.txt'; "
            + "Start-Process -WindowStyle Hidden -WorkingDirectory (Get-Location).ProviderPath -FilePath powershell -ArgumentList '-NoProfile','-NonInteractive','-Command',"
            + "('while (1) { [System.IO.File]::AppendAllText(''' + $tick + ''', 1); [System.Threading.Thread]::Sleep(100) }'); "
            + "while (-not (Test-Path tick.txt)) { Start-Sleep -Milliseconds 50 }; Write-Output 'ticking'; Start-Sleep -Seconds 300";
        ToolRun run = await toolHost.Host.ExecuteAsync("shell", "{\"command\":\"" + Command + "\",\"timeoutMs\":12000}", timeoutMs: 12_000);
        Assert.True(File.Exists(Path.Combine(grant.RootPath, "tick.txt")), run.Text);
        long stoppedAt = new FileInfo(Path.Combine(grant.RootPath, "tick.txt")).Length;

        // Time passes while the tool host does real work; a survivor would go on writing its file meanwhile.
        ToolRun after = await toolHost.Host.ExecuteAsync("shell", """{"command":"Get-ChildItem | Out-Null; 'still serving'"}""");
        ToolRun again = await toolHost.Host.ExecuteAsync("shell", """{"command":"Get-ChildItem | Out-Null; 'still serving'"}""");

        Assert.Equal((ToolStatus.TimedOut, ErrorCodes.ToolTimedOut.Value, EffectCertainty.Committed), (run.Status, run.ErrorCode, run.Receipt.Effect));
        Assert.Contains("ticking", run.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.True(stoppedAt > 0);
        Assert.Equal(stoppedAt, new FileInfo(Path.Combine(grant.RootPath, "tick.txt")).Length);
        Assert.Contains("still serving", after.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Equal((ToolStatus.Succeeded, 0), (again.Status, again.ExitCode));
    }

    [Fact]
    public async Task A_cancelled_command_is_stopped_at_once_and_the_tool_host_goes_on_serving()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.ReadOnly);
        ToolExecuteBody call = toolHost.Host.NewCall("shell", """{"command":"Write-Output 'running'; Start-Sleep -Seconds 300"}""");
        bool cancelled = false;
        long cancelledAt = 0;
        toolHost.Host.OnOutput = async _ =>
        {
            if (!cancelled)
            {
                cancelled = true;
                cancelledAt = TimeProvider.System.GetTimestamp();
                await toolHost.Host.RequestAsync(ToolHostMethods.Cancel, new ToolCancelBody(call.OpId));
            }
        };
        var others = new List<Envelope>();

        ToolRun run = await toolHost.Host.CompleteAsync(await toolHost.Host.RequestAsync(ToolHostMethods.Execute, call), others.Add);
        TimeSpan toStop = TimeProvider.System.GetElapsedTime(cancelledAt);
        if (others.Count == 0)
        {
            others.Add(await toolHost.Host.ReceiveAsync());
        }

        toolHost.Host.OnOutput = null;
        ToolRun next = await toolHost.Host.ExecuteAsync("shell", """{"command":"echo next","shell":"cmd"}""");

        Assert.Equal((ToolStatus.Cancelled, ErrorCodes.ToolCancelled.Value, EffectCertainty.None), (run.Status, run.ErrorCode, run.Receipt.Effect));
        Assert.InRange(toStop, TimeSpan.Zero, TimeSpan.FromSeconds(2));
        Assert.Equal(ToolHostMethods.Ack, Assert.Single(others).Method);
        Assert.Equal((ToolStatus.Succeeded, 0), (next.Status, next.ExitCode));
    }

    [Fact]
    public async Task The_output_of_a_command_is_read_as_the_utf_8_it_was_written_in()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await File.WriteAllTextAsync(Path.Combine(grant.RootPath, "names.txt"), "Zoë ✓ 日本\n", new UTF8Encoding(false), Ct);
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.ReadOnly);

        ToolRun powershell = await toolHost.Host.ExecuteAsync("shell", """{"command":"Write-Output 'héllo ✓ 日本'"}""");
        ToolRun cmd = await toolHost.Host.ExecuteAsync("shell", """{"command":"type names.txt","shell":"cmd"}""");

        Assert.Equal("héllo ✓ 日本", powershell.Data<ShellData>().Tail.Trim());
        Assert.Equal("Zoë ✓ 日本", cmd.Data<ShellData>().Tail.Trim());

        // A fresh child inherits the console's code page, even when the outer shell cannot open NUL.
        // Its diagnostics and its exit code must still reach the model unchanged.
        ToolRun child = await toolHost.Host.ExecuteAsync("shell", """{"command":"cmd /d /c echo Zoë ✓ 日本 & echo note 1>&2 & exit /b 23","shell":"cmd"}""");
        Assert.Equal(23, child.ExitCode);
        Assert.Equal(["Zoë ✓ 日本", "note"], child.Data<ShellData>().Tail.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task A_tool_host_started_for_a_directory_that_is_not_the_granted_one_refuses_to_serve()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        ToolHostConfig forged = ToolHostConfig.For(grant with { FileId = grant.FileId + 1 }, ContainmentTier.ReadOnly, contained: true, ToolBench.Interpreters);

        await using ContainedToolHost toolHost = await ContainedToolHost.LaunchAsync(fixture, grant, ContainmentTier.ReadOnly, forged);
        ContainedExit exit = await toolHost.Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        Assert.Equal(4, exit.ExitCode);
        Assert.Null(await toolHost.Host.TryReceiveAsync());
    }

    [Fact]
    public async Task A_tool_host_started_without_its_configuration_says_how_it_is_used()
    {
        Assert.Equal(2, await Program.Main([]));
        Assert.Equal(2, await Program.Main(["--config"]));
        Assert.Equal(2, await Program.Main(["--other", "x"]));
        Assert.Equal(2, await Program.Main(["--config", "not base64 !"]));
        Assert.Equal(2, await Program.Main(["--config", Convert.ToBase64String("{\"tier\":\"write\"}"u8)]));
    }

    /// <summary>A Windows path as it stands inside a JSON string.</summary>
    private static string Escape(string path) => path.Replace("\\", "\\\\", StringComparison.Ordinal);
}
