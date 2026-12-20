using Ag1.Domain.Containment;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// 2026-12-11, a 171-minute run: <c>| tail -40</c>, <c>| head -50</c> and <c>grep</c> found no program in the sandbox, and each command
/// was run again with the user's full rights, where it failed the same way. Measured here in a real container: the names Windows
/// PowerShell and cmd print are read into the receipt, for the Host to look for outside the sandbox, and the model reads the
/// PowerShell way.
/// </summary>
public sealed class MissingProgramTests
{
    [Fact]
    public async Task A_unix_command_in_powershell_and_cmd_is_named_in_the_receipt_with_the_powershell_way()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.Write);

        ToolRun powershell = await ShellAsync(toolHost, "'a','b' | tail -n 1", "powershell");
        ToolRun cmd = await ShellAsync(toolHost, "echo a | tail -n 1", "cmd");

        foreach (ToolRun run in (ToolRun[])[powershell, cmd])
        {
            ShellData data = run.Data<ShellData>();
            Assert.True(run.ExitCode is not null and not 0, $"{(ReferenceEquals(run, cmd) ? "cmd" : "powershell")} {run.Status} {run.ErrorCode} {data.Tail}");
            Assert.Equal(SandboxHints.Program, data.Blocked);
            Assert.Equal(["tail"], data.Missing!);
            Assert.Equal("'tail' is a Unix command, and Windows has no program by that name: in PowerShell for tail -n N use Select-Object -Last N.", data.Note);
        }
    }

    [Fact]
    public async Task A_program_named_at_the_start_of_a_long_output_is_found_as_well_as_one_named_at_its_end()
    {
        // 2026-12-11: a long output is read at its start too. Here the sandbox's missing program is named first, and some 450 KB follow.
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.Write);

        ToolRun run = await ShellAsync(toolHost, "'a','b' | tail -n 1; 1..9000 | ForEach-Object { 'padding line {0:D5} of a long log, nothing to see here' -f $_ }; exit 1", "powershell");

        ShellData data = run.Data<ShellData>();
        Assert.True(data.OutputBytes > 400_000, $"{data.OutputBytes} bytes");
        Assert.DoesNotContain("tail", data.Tail, StringComparison.Ordinal);
        Assert.Equal((1, SandboxHints.Program), (run.ExitCode, data.Blocked));
        Assert.Equal(["tail"], data.Missing!);
        Assert.Equal("'tail' is a Unix command, and Windows has no program by that name: in PowerShell for tail -n N use Select-Object -Last N.", data.Note);
    }

    private static Task<ToolRun> ShellAsync(ContainedToolHost toolHost, string command, string shell)
    {
        string json = System.Text.Json.JsonSerializer.Serialize(command, StringJson.Default.String);
        return toolHost.Host.ExecuteAsync("shell", "{\"command\":" + json + ",\"shell\":\"" + shell + "\"}", 60_000);
    }
}
