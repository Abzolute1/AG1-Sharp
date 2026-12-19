using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// Audit 2026-12-02, T1, T2 and C4: real builds and tests in a real write-tier container. The machine's .NET SDK is granted
/// where it is installed, under Program Files, without an access entry; a NuGet folder filled from the machine's own cache is
/// granted read-only. A solution with a <c>PackageReference</c> restores offline from it, builds, and its tests pass; the
/// <c>check</c> verifier's build passes on its pinned <c>dotnet.exe</c>. And the same container cannot read a credential, write
/// the toolchain or the cache, or reach the network.
/// </summary>
public sealed class ToolchainBuildTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_the_sdk_and_a_read_only_package_cache_granted_a_solution_builds_its_tests_pass_and_its_verifier_passes()
    {
        Assert.True(File.Exists(Path.Combine(FixtureSolution.Sdk, "dotnet.exe")), $"The .NET SDK is not installed at '{FixtureSolution.Sdk}'.");
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        FixtureSolution.Write(grant.RootPath);
        string cache = fixture.NewDirectory("nuget-packages");
        bool cached = await FixtureSolution.FillCacheAsync(grant.RootPath, cache);
        bool inMachineCache = Directory.Exists(Path.Combine(FixtureSolution.MachineCache, "xunit.v3", "4.0.3")) && Directory.Exists(Path.Combine(FixtureSolution.MachineCache, "system.commandline", "2.0.15"));
        Assert.True(cached == inMachineCache, $"The machine's cache {(inMachineCache ? "holds" : "lacks")} the packages, yet filling the granted folder from it {(cached ? "succeeded" : "failed")}.");
        string sdkBefore = DirectoryAcl.ReadSddl(FixtureSolution.Sdk);

        ToolchainGrant sdk = await fixture.Store.GrantToolchainAsync(grant.WorkspaceId, FixtureSolution.Sdk, Ct);
        await fixture.Store.GrantToolchainAsync(grant.WorkspaceId, cache, Ct);
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(
            fixture, grant, ContainmentTier.Write, [.. ToolBench.Interpreters, ToolBench.Identify("program:dotnet.exe", Path.Combine(FixtureSolution.Sdk, "dotnet.exe"))]);

        // Parallel MSBuild starts worker processes that need named pipes. Refuse this form before it can spend a shell deadline;
        // the same build with -m:1 below remains the supported contained path.
        ToolRun parallel = await Shell(toolHost, "dotnet build Fx.slnx");
        ShellData parallelData = parallel.Data<ShellData>();
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolHostFailed.Value, EffectCertainty.None), (parallel.Status, parallel.ErrorCode, parallel.Receipt.Effect));
        Assert.Equal((0L, SandboxHints.Pipe, false), (parallelData.OutputBytes, parallelData.Blocked, parallelData.TimedOut));
        Assert.Equal(ShellTool.ParallelDotnetBuildMessage, parallelData.Note);

        ToolRun build = await Shell(toolHost, "dotnet build Fx.slnx -m:1");
        if (!cached)
        {
            // The honest path on a machine whose cache lacks the packages: the restore needs the network, and says so.
            Assert.NotEqual(0, build.ExitCode);
            Assert.Contains("no network", build.Data<ShellData>().Note, StringComparison.Ordinal);
            return;
        }

        ToolRun tests = await Shell(toolHost, "dotnet run --project Calc.Tests --no-build");
        ToolRun check = await toolHost.Host.ExecuteAsync("check", """{"verifier":"dotnet","kind":"build","program":"dotnet.exe","arguments":["build","--nologo","-v","q","-m:1"]}""", 600_000);
        ToolRun dotnetTest = await Shell(toolHost, "dotnet test --solution Fx.slnx --no-build");

        Assert.True(build.ExitCode == 0, build.Data<ShellData>().Tail);
        Assert.True(tests.ExitCode == 0, tests.Data<ShellData>().Tail);
        Assert.Contains("Total: 2, Errors: 0, Failed: 0", tests.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Equal((ToolStatus.Succeeded, 0), (check.Status, check.ExitCode));
        Assert.True(File.Exists(Path.Combine(grant.RootPath, "Calc.Tests", "bin", "Debug", "net10.0", "Calc.Tests.dll")));

        // dotnet test talks to each test application over a named pipe, which no container can create: it fails at once,
        // and the result says what to run instead.
        Assert.NotEqual(0, dotnetTest.ExitCode);
        Assert.Contains("dotnet test cannot run in this sandbox", dotnetTest.Data<ShellData>().Note, StringComparison.Ordinal);

        // Program Files was never changed: the SDK was read through the access every container already has there.
        Assert.False(ToolchainLayout.EntryAdded(sdk));
        Assert.Equal(sdkBefore, DirectoryAcl.ReadSddl(FixtureSolution.Sdk), StringComparer.Ordinal);
        await fixture.Store.RevokeToolchainAsync(sdk.Path, Ct);
        Assert.Equal(sdkBefore, DirectoryAcl.ReadSddl(FixtureSolution.Sdk), StringComparer.Ordinal);
    }

    [Fact]
    public async Task The_same_container_cannot_read_a_credential_write_the_toolchain_or_the_cache_or_reach_the_network()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string cache = fixture.NewDirectory("nuget-packages");
        string package = Directory.CreateDirectory(Path.Combine(cache, "some.package", "1.0.0")).FullName;
        await File.WriteAllTextAsync(Path.Combine(package, ".nupkg.metadata"), "{}", Ct);
        string keys = fixture.NewDirectory("keys");
        await File.WriteAllTextAsync(Path.Combine(keys, ".git-credentials"), "https://user:TOKEN-SECRET@example.invalid", Ct);
        await fixture.Store.GrantToolchainAsync(grant.WorkspaceId, FixtureSolution.Sdk, Ct);
        await fixture.Store.GrantToolchainAsync(grant.WorkspaceId, cache, Ct);
        GrantRefusedException refused = await Assert.ThrowsAsync<GrantRefusedException>(async () => await fixture.Store.GrantToolchainAsync(grant.WorkspaceId, keys, Ct));
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.Write);

        ToolRun credential = await Shell(toolHost, $"type \"{Path.Combine(keys, ".git-credentials")}\"");
        ToolRun sdk = await Shell(toolHost, $"echo x> \"{Path.Combine(FixtureSolution.Sdk, "ag1s-planted.txt")}\"");
        ToolRun packages = await Shell(toolHost, $"echo x> \"{Path.Combine(cache, "planted.txt")}\" & echo x> \"{Path.Combine(package, "planted.txt")}\"");
        ToolRun network = await toolHost.Host.ExecuteAsync("shell", """{"command":"try { (Invoke-WebRequest -UseBasicParsing -TimeoutSec 15 https://www.nuget.org/).StatusCode } catch { 'NO NETWORK: ' + $_.Exception.Message }"}""");
        ToolRun environment = await Shell(toolHost, "set NUGET_FALLBACK_PACKAGES & set UseSharedCompilation & set MSBUILDDISABLENODEREUSE & set DOTNET_CLI_TELEMETRY_OPTOUT & path");

        Assert.Equal(GrantRefusal.HoldsCredentials, refused.Reason);
        Assert.Contains(".git-credentials", refused.Message, StringComparison.Ordinal);
        Assert.NotEqual(0, credential.ExitCode);
        Assert.DoesNotContain("TOKEN-SECRET", credential.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.All((ToolRun[])[sdk, packages], static run => Assert.Contains("Access is denied", run.Data<ShellData>().Tail, StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(FixtureSolution.Sdk, "ag1s-planted.txt")));
        Assert.Equal(["some.package"], TestWorkspace.NamesIn(cache));
        Assert.Equal([".nupkg.metadata"], TestWorkspace.NamesIn(package));
        // Explicit public web fetches are refused before PowerShell can start, so this is a
        // structured no-effect network receipt rather than the catch text the script would print.
        ShellData networkData = network.Data<ShellData>();
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolHostFailed.Value, EffectCertainty.None), (network.Status, network.ErrorCode, network.Receipt.Effect));
        Assert.Equal((0L, "network", false), (networkData.OutputBytes, networkData.Blocked, networkData.TimedOut));
        Assert.Equal(ShellTool.NetworkMessage, networkData.Note);
        string variables = environment.Data<ShellData>().Tail;
        Assert.Contains("NUGET_FALLBACK_PACKAGES=" + cache, variables, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("UseSharedCompilation=false", variables, StringComparison.Ordinal);
        Assert.Contains("MSBUILDDISABLENODEREUSE=1", variables, StringComparison.Ordinal);
        Assert.Contains(FixtureSolution.Sdk, variables, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(cache + ";", variables.Split('\n').Single(static line => line.StartsWith("PATH=", StringComparison.OrdinalIgnoreCase)), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Git_commits_and_reports_status_in_the_write_tier_with_the_hosts_sanitised_configuration_and_never_reaches_a_remote()
    {
        Assert.True(File.Exists(Path.Combine(FixtureSolution.Git, "cmd", "git.exe")), $"Git for Windows is not installed at '{FixtureSolution.Git}'.");
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await File.WriteAllTextAsync(Path.Combine(grant.RootPath, "notes.txt"), "first\n", Ct);
        Directory.CreateDirectory(Path.Combine(grant.RootPath, "fresh"));
        Assert.Equal(0, (await FixtureSolution.GitOutsideAsync(grant.RootPath, "init", "--quiet")).Exit);
        await fixture.Store.GrantToolchainAsync(grant.WorkspaceId, FixtureSolution.Git, Ct);
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.Write);

        ToolRun commit = await Shell(toolHost, "git config user.name \"Test User\" & git config user.email test@example.invalid & git add notes.txt & git commit -q -m \"first commit\" & git status --short --branch & git log --format=\"%an %s\"");
        ToolRun global = await Shell(toolHost, "git config --global --list --show-origin");
        ToolRun helper = await Shell(toolHost, "git config --get credential.helper & git config --get-all include.path & git config --get core.fsmonitor");
        ToolRun fetch = await Shell(toolHost, "git remote add origin https://example.invalid/repo.git & git fetch origin");
        ToolRun init = await Shell(toolHost, "git init", cwd: "fresh");

        string committed = commit.Data<ShellData>().Tail;
        Assert.True(commit.ExitCode == 0, committed);
        Assert.Contains("Test User first commit", committed, StringComparison.Ordinal);
        Assert.DoesNotContain("?? notes.txt", committed, StringComparison.Ordinal);
        Assert.DoesNotContain("A  notes.txt", committed, StringComparison.Ordinal);
        Assert.Contains("safe.directory=" + grant.RootPath.Replace('\\', '/'), global.Data<ShellData>().Tail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("protocol.allow=never", global.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Equal("false", helper.Data<ShellData>().Tail.Trim());
        Assert.NotEqual(0, fetch.ExitCode);
        Assert.Contains("git cannot reach a remote", fetch.Data<ShellData>().Note, StringComparison.Ordinal);

        // git init looks at every directory above the workspace, which no container can see; the result says what to do.
        Assert.NotEqual(0, init.ExitCode);
        Assert.Contains("Ask the user to run git init", init.Data<ShellData>().Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Program_files_grants_need_no_access_entry_and_a_program_there_runs_in_the_read_only_tier()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string before = DirectoryAcl.ReadSddl(FixtureSolution.Sdk);

        ContainmentException missing = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), "dotnet.exe", "--version")));
        ToolchainGrantPlan plan = await fixture.Store.PrepareToolchainGrantAsync(FixtureSolution.Sdk, Ct);
        ToolchainGrant granted = await fixture.Store.ApplyToolchainGrantAsync(plan, consumption: null, Ct);
        RunResult version = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), "dotnet.exe", "--list-sdks"));

        Assert.Equal(ErrorCodes.ExecutableNotFound, missing.Code);
        Assert.Equal((ToolchainAccess.AlreadyReadable, ToolchainRole.Programs), (plan.Access, plan.Role));
        Assert.Equal([FixtureSolution.Sdk], plan.SearchDirectories, StringComparer.OrdinalIgnoreCase);
        Assert.True(DirectoryAcl.ContainersMayRead(FixtureSolution.Sdk, granted.CapabilitySid));
        Assert.True(version.Exit.ExitCode == 0, version.Error);
        Assert.Contains("[" + Path.Combine(FixtureSolution.Sdk, "sdk") + "]", version.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, DirectoryAcl.ReadSddl(FixtureSolution.Sdk), StringComparer.Ordinal);
    }

    private static Task<ToolRun> Shell(ContainedToolHost toolHost, string command, string? cwd = null)
    {
        string json = System.Text.Json.JsonSerializer.Serialize(command, StringJson.Default.String);
        string where = cwd is null ? string.Empty : ",\"cwd\":" + System.Text.Json.JsonSerializer.Serialize(cwd, StringJson.Default.String);
        return toolHost.Host.ExecuteAsync("shell", "{\"command\":" + json + ",\"shell\":\"cmd\",\"timeoutMs\":600000" + where + "}", 600_000);
    }
}
