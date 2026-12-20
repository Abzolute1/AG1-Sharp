using Ag1.Domain.Containment;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// 2026-12-10, a 92-minute unattended run: a contained shell could not delete a workspace file, and the node verifier failed
/// with "EPERM: operation not permitted, lstat 'C:\'" where shell had passed only after its rerun with the user's rights. Neither
/// is the workspace's rights: the files are the container's to change (its .NET calls change them), and what fails is the way
/// a path is resolved, through a folder no container can read (the volume root, CapabilityNames.Traverse). Measured here in
/// real containers: what fails, what works in its place, and what the model is told.
/// </summary>
public sealed class VolumeRootTests
{
    // Only the temporary directory creation uses the extended path. The two realpath
    // implementations still see the same ordinary, absolute DOS path under the profile.
    private const string TempFolder = "const fs=require('fs'),os=require('os'),path=require('path');"
        + "const folder=fs.mkdtempSync(path.toNamespacedPath(path.join(os.tmpdir(),'t-')));"
        + "const target=path.join(os.tmpdir(),path.basename(folder));";
    private const string Realpath = TempFolder + "console.log(fs.realpathSync(target).length>0)";
    private const string Native = TempFolder + "console.log('native',fs.realpathSync.native(target).length>0,fs.realpathSync.native('.').length>0)";

    /// <summary>What CheckSpec adds to a check the sandbox stopped.</summary>
    private const string NeverRerun = "The sandbox stopped this check, at least in part, so its failure alone is no evidence against the code; a check is never run again with the user's full rights, so where shell passed only in such a rerun, the check fails until the work no longer needs what the sandbox blocks.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PowerShell_item_cmdlets_refuse_a_relative_path_say_why_and_the_full_path_works()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.Write);
        string root = grant.RootPath;
        foreach (string name in (string[])["a.txt", "b.txt", "c.txt", "e.txt"])
        {
            await File.WriteAllTextAsync(Path.Combine(root, name), "x", Ct);
        }

        Directory.CreateDirectory(Path.Combine(root, "d"));
        await File.WriteAllTextAsync(Path.Combine(root, "d", "x.txt"), "x", Ct);

        ToolRun remove = await PowerShellAsync(toolHost, "Remove-Item a.txt");
        ToolRun rename = await PowerShellAsync(toolHost, "Rename-Item b.txt b2.txt");
        ToolRun move = await PowerShellAsync(toolHost, "Move-Item c.txt d");
        ToolRun folder = await PowerShellAsync(toolHost, "Remove-Item d -Recurse");
        ToolRun hidden = await PowerShellAsync(toolHost, "Remove-Item a.txt; 'after'");

        foreach (ToolRun refused in (ToolRun[])[remove, rename, move, folder])
        {
            ShellData data = refused.Data<ShellData>();
            Assert.True(refused.ExitCode == 1, data.Tail);
            Assert.Contains("Item : Access is denied", data.Tail, StringComparison.Ordinal);
            // 2026-12-11: told, and nothing blocked, so nothing is run again with full rights: the full path below works here.
            Assert.Equal((SandboxHints.ItemNote, (string?)null), (data.Note, data.Blocked));
        }

        // A later statement ends the command with 0: the model is still told, and nothing is run again.
        Assert.Equal((0, SandboxHints.ItemHiddenLead + SandboxHints.ItemNote, (string?)null), (hidden.ExitCode, hidden.Data<ShellData>().Note, hidden.Data<ShellData>().Blocked));
        Assert.True(File.Exists(Path.Combine(root, "a.txt")) && File.Exists(Path.Combine(root, "b.txt")) && File.Exists(Path.Combine(root, "c.txt")) && Directory.Exists(Path.Combine(root, "d")));

        // What the note offers, each with the full path.
        ToolRun works = await PowerShellAsync(
            toolHost,
            "Remove-Item (Join-Path $PWD.ProviderPath 'a.txt'); Rename-Item -LiteralPath (Join-Path $PWD.ProviderPath 'b.txt') -NewName b2.txt; "
            + "Move-Item -LiteralPath (Join-Path $PWD.ProviderPath 'c.txt') -Destination (Join-Path $PWD.ProviderPath 'd'); "
            + "[IO.File]::Move((Join-Path $PWD.ProviderPath 'e.txt'), (Join-Path $PWD.ProviderPath 'e2.txt')); [IO.File]::Delete((Join-Path $PWD.ProviderPath 'e2.txt')); "
            + "[IO.Directory]::Delete((Join-Path $PWD.ProviderPath 'd'), $true); 'done'");
        Assert.True(works.ExitCode == 0 && works.Data<ShellData>().Note is null, works.Data<ShellData>().Tail);
        Assert.Equal(["b2.txt"], Directory.GetFileSystemEntries(root).Select(Path.GetFileName), StringComparer.Ordinal);
    }

    /// <summary>
    /// 2026-12-11, trial of candidate 5bb57a4 (session ses_01a263fc9bf57541b4c8722974ca7196): deleting a file took the model four calls.
    /// Its calls, exactly: Remove-Item (Join-Path $PWD 'name') twice, each refused with exit code 0, then [IO.File]::Delete with $PWD, "path's
    /// format is not supported", then (Get-Item name).FullName, which worked. $PWD is ws:\ (the harness's drive: the shell cannot stand at
    /// the real path, Set-Location to it is refused), so each of the first three named a ws: path. Each refusal is now told so that it cannot
    /// pass for success, with the path that works; that path is shown to work.
    /// </summary>
    [Fact]
    public async Task The_trials_delete_calls_are_each_told_that_nothing_was_deleted_and_the_real_path_they_name_deletes()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.Write);
        string probe = Path.Combine(grant.RootPath, "debug-probe.mjs");
        await File.WriteAllTextAsync(probe, "x", Ct);

        ToolRun where = await PowerShellAsync(toolHost, "$PWD.Path; Join-Path $PWD 'debug-probe.mjs'; try { Set-Location -LiteralPath $PWD.ProviderPath -ErrorAction Stop; 'moved' } catch { $_.Exception.Message }");
        ToolRun cmdlet = await PowerShellAsync(toolHost, "Remove-Item (Join-Path $PWD 'debug-probe.mjs'); Test-Path debug-probe.mjs");
        ToolRun dotnet = await PowerShellAsync(toolHost, "[System.IO.File]::Delete((Join-Path $PWD 'debug-probe.mjs')); Test-Path (Join-Path $PWD 'debug-probe.mjs')");

        Assert.Equal(["ws:\\", "ws:\\debug-probe.mjs", "Access is denied"], where.Data<ShellData>().Tail.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
        Assert.Equal((0, SandboxHints.ItemHiddenLead + SandboxHints.ItemNote, (string?)null), (cmdlet.ExitCode, cmdlet.Data<ShellData>().Note, cmdlet.Data<ShellData>().Blocked));
        Assert.Contains("format is not supported", dotnet.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Equal((0, SandboxHints.DriveNote, (string?)null), (dotnet.ExitCode, dotnet.Data<ShellData>().Note, dotnet.Data<ShellData>().Blocked));
        Assert.True(File.Exists(probe));

        ToolRun told = await PowerShellAsync(toolHost, "Remove-Item (Join-Path $PWD.ProviderPath 'debug-probe.mjs'); Test-Path debug-probe.mjs");
        Assert.True(told.ExitCode == 0 && told.Data<ShellData>().Note is null, told.Data<ShellData>().Tail);
        Assert.False(File.Exists(probe));
    }

    [Fact]
    public async Task Cmd_del_is_refused_even_with_a_full_path_while_ren_move_and_rmdir_work()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.Write);
        string root = grant.RootPath;
        await File.WriteAllTextAsync(Path.Combine(root, "i.txt"), "x", Ct);
        await File.WriteAllTextAsync(Path.Combine(root, "j.txt"), "x", Ct);

        ToolRun del = await CmdAsync(toolHost, "del \"" + Path.Combine(root, "i.txt") + "\"");
        ToolRun others = await CmdAsync(toolHost, "ren j.txt j2.txt & move j2.txt j3.txt & mkdir k & rmdir k");

        // cmd prints only "Access is denied.", as it does for any refusal, which says nothing a note could rest on.
        Assert.Equal((1, (string?)null, (string?)null), (del.ExitCode, del.Data<ShellData>().Note, del.Data<ShellData>().Blocked));
        Assert.Contains("Access is denied.", del.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(root, "i.txt")));
        Assert.True(others.ExitCode == 0, others.Data<ShellData>().Tail);
        Assert.Equal(["i.txt", "j3.txt"], Directory.GetFileSystemEntries(root).Select(Path.GetFileName).Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_node_check_that_resolves_a_real_path_with_javascript_fails_says_why_and_that_no_rerun_follows()
    {
        string source = Path.Combine(DevToolchains(), "nodejs", "node.exe");
        Assert.SkipUnless(File.Exists(source), "The Node build 'nodejs' is not in artifacts\\dev-toolchains on this machine.");
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string node = Path.Combine(fixture.NewDirectory("node"), "node.exe");
        File.Copy(source, node);
        await fixture.Store.GrantToolchainAsync(grant.WorkspaceId, Path.GetDirectoryName(node)!, Ct);
        await File.WriteAllTextAsync(Path.Combine(grant.RootPath, "realpath.js"), Realpath, Ct);
        await File.WriteAllTextAsync(Path.Combine(grant.RootPath, "native.js"), Native, Ct);

        // As the Host starts a check: the verifier's own container, with node pinned as the verifier's program.
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(
            fixture, grant, ContainmentTier.Write, [.. ToolBench.Interpreters, ToolBench.Identify("program:node.exe", node)], ContainerRole.Verifier);

        ToolRun failed = await toolHost.Host.ExecuteAsync("check", """{"verifier":"node","kind":"test","program":"node.exe","arguments":["realpath.js"]}""", 120_000);
        ToolRun passed = await toolHost.Host.ExecuteAsync("check", """{"verifier":"node","kind":"test","program":"node.exe","arguments":["native.js"]}""", 120_000);

        ShellData data = failed.Data<ShellData>();
        Assert.True(failed.ExitCode == 1, data.Tail);
        Assert.Contains("EPERM: operation not permitted, lstat 'C:\\'", data.Tail, StringComparison.Ordinal);
        Assert.Equal((SandboxHints.FoldersNote + SandboxHints.RealpathNote, SandboxHints.Folders), (data.Note, data.Blocked));
        Assert.EndsWith("\nnote: " + SandboxHints.FoldersNote + SandboxHints.RealpathNote + " " + NeverRerun, failed.Text, StringComparison.Ordinal);
        Assert.True(passed.ExitCode == 0, passed.Data<ShellData>().Tail);
        Assert.Contains("native true true", passed.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.DoesNotContain("note:", passed.Text, StringComparison.Ordinal);
    }

    private static Task<ToolRun> PowerShellAsync(ContainedToolHost toolHost, string command) => ShellAsync(toolHost, command, "powershell");

    private static Task<ToolRun> CmdAsync(ContainedToolHost toolHost, string command) => ShellAsync(toolHost, command, "cmd");

    private static Task<ToolRun> ShellAsync(ContainedToolHost toolHost, string command, string shell)
    {
        string json = System.Text.Json.JsonSerializer.Serialize(command, StringJson.Default.String);
        return toolHost.Host.ExecuteAsync("shell", "{\"command\":" + json + ",\"shell\":\"" + shell + "\"}", 60_000);
    }

    private static string DevToolchains()
    {
        for (DirectoryInfo? at = new(AppContext.BaseDirectory); at is not null; at = at.Parent)
        {
            string candidate = Path.Combine(at.FullName, "artifacts", "dev-toolchains");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(AppContext.BaseDirectory, "artifacts", "dev-toolchains");
    }
}
