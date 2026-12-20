using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Design spec AC-2.04 and SI-04: a contained child sees only the allowlisted variables, and every profile
/// and temporary directory variable points into the session scratch directory.
/// </summary>
public sealed class EnvironmentTests
{
    private static readonly string[] Allowlist =
    [
        "AG1S_SESSION", "AG1S_TIER", "APPDATA", "ComSpec", "PSModulePath", "HOME", "LOCALAPPDATA", "NUMBER_OF_PROCESSORS", "OS", "PATH",
        "PATHEXT", "PROCESSOR_ARCHITECTURE", "SystemRoot", "TEMP", "TMP", "USERPROFILE", "windir",

        // The machine's folders and the toolchain settings (audit 2026-12-02, T1, T2, T16): no secret, every one fixed.
        "SystemDrive", "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "CommonProgramFiles", "CommonProgramFiles(x86)", "CommonProgramW6432",
        "ProgramData", "ALLUSERSPROFILE", "DOTNET_CLI_HOME", "DOTNET_NOLOGO", "DOTNET_CLI_TELEMETRY_OPTOUT", "DOTNET_SKIP_FIRST_TIME_EXPERIENCE",
        "DOTNET_GENERATE_ASPNET_CERTIFICATE", "DOTNET_ADD_GLOBAL_TOOLS_TO_PATH", "DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE", "NuGetAudit",
        "MSBUILDDISABLENODEREUSE", "UseSharedCompilation", "npm_config_update_notifier", "npm_config_fund", "npm_config_audit",
        "PIP_DISABLE_PIP_VERSION_CHECK", "PIP_NO_INPUT", "PYTHONIOENCODING", "GIT_CONFIG_NOSYSTEM", "GIT_CONFIG_GLOBAL", "GIT_TERMINAL_PROMPT",
        "GIT_CEILING_DIRECTORIES", "GCM_INTERACTIVE", "GOPATH", "GOCACHE", "GOMODCACHE", "GOPROXY", "GOTOOLCHAIN", "GOTELEMETRY", "CARGO_HOME",
        "CARGO_NET_OFFLINE",

        // No MSBuild server, and Node runs a script by the path it was given (audit 2026-12-02, W).
        "MSBUILDUSESERVER", "DOTNET_CLI_USE_MSBUILD_SERVER", "NODE_OPTIONS", "NODE_DISABLE_COMPILE_CACHE",
    ];

    [Theory]
    [InlineData(ContainmentTier.ReadOnly, "T1")]
    [InlineData(ContainmentTier.Write, "T2")]
    [InlineData(ContainmentTier.WriteNet, "T3")]
    public async Task The_child_sees_exactly_the_allowlist_with_the_profile_redirected_into_its_scratch_directory(ContainmentTier tier, string tierName)
    {
        Environment.SetEnvironmentVariable("AG1S_CANARY_SECRET", "must-not-reach-the-child");
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        SessionId session = fixture.NewSession();
        string scratch = Path.Combine(fixture.Options.DataRoot, "sessions", session.ToString(), "scratch-t" + (int)tier);

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, tier, session, ProbeToolchain.ProbePath, "env"));

        Assert.True(run.Exit.ExitCode == 0, run.Error);
        Dictionary<string, string> variables = run.Lines
            .Where(static line => !line.StartsWith("CWD ", StringComparison.Ordinal))
            .Select(static line => line.Split('=', 2))
            .ToDictionary(static parts => parts[0], static parts => parts[1], StringComparer.Ordinal);
        Assert.Equal(Allowlist.Order(StringComparer.Ordinal), variables.Keys.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "Modules"), variables["PSModulePath"], StringComparer.OrdinalIgnoreCase);
        Assert.Equal("1", variables["NODE_DISABLE_COMPILE_CACHE"]);
        Assert.DoesNotContain("must-not-reach-the-child", run.Output, StringComparison.Ordinal);
        foreach (string redirected in (string[])["USERPROFILE", "HOME", "APPDATA", "LOCALAPPDATA", "TEMP", "TMP", "DOTNET_CLI_HOME", "GIT_CONFIG_GLOBAL", "GOPATH", "CARGO_HOME", "GOMODCACHE"])
        {
            Assert.StartsWith(scratch + @"\", variables[redirected], StringComparison.OrdinalIgnoreCase);
            Assert.True(redirected is "GIT_CONFIG_GLOBAL" or "GOPATH" or "CARGO_HOME" or "GOMODCACHE" || Directory.Exists(variables[redirected]), $"{redirected} points at '{variables[redirected]}', which does not exist");
        }

        // The temporary folder Windows gives the child lies exactly as deep as the Host's start reckons (D-P8-84).
        Assert.Equal(Path.TrimEndingDirectorySeparator(fixture.Options.DataRoot).Length + Ag1.Security.Windows.Launching.SandboxTemp.Depth, variables["TEMP"].Length);
        Assert.Equal(tierName, variables["AG1S_TIER"]);
        Assert.Equal(session.ToString(), variables["AG1S_SESSION"]);
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.Windows), variables["SystemRoot"], StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(grant.RootPath, variables["PATH"], StringComparison.OrdinalIgnoreCase);
        Assert.Equal("CWD " + scratch, run.Lines.Single(static line => line.StartsWith("CWD ", StringComparison.Ordinal)), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Added_variables_reach_the_child_beside_the_allowlist_which_they_leave_unchanged()
    {
        // Plan revision 107, design notes C6: an MCP server's variables from the vault.
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        SessionId session = fixture.NewSession();
        var added = new Dictionary<string, string>(StringComparer.Ordinal) { ["MCP_TOKEN"] = "value-of-the-token", ["_Other_9"] = string.Empty, ["LONG"] = new string('v', 8192) };
        LaunchRequest request = ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, session, ProbeToolchain.ProbePath, "env") with { Variables = added };

        RunResult run = await fixture.RunAsync(request);

        Assert.True(run.Exit.ExitCode == 0, run.Error);
        Dictionary<string, string> variables = run.Lines
            .Where(static line => !line.StartsWith("CWD ", StringComparison.Ordinal))
            .Select(static line => line.Split('=', 2))
            .ToDictionary(static parts => parts[0], static parts => parts[1], StringComparer.Ordinal);
        Assert.Equal(Allowlist.Concat(added.Keys).Order(StringComparer.Ordinal), variables.Keys.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(("value-of-the-token", string.Empty, 8192), (variables["MCP_TOKEN"], variables["_Other_9"], variables["LONG"].Length));
        Assert.Equal("T1", variables["AG1S_TIER"]);
        IReadOnlyList<JournalEvent> stored = await WorkspaceEventsAsync(fixture, grant);
        Assert.Contains(stored, static stored => string.Equals(stored.Type, EventTypes.ContainmentLaunched, StringComparison.Ordinal));
        Assert.DoesNotContain(stored, static stored => System.Text.Encoding.UTF8.GetString(stored.Payload.Span).Contains("value-of-the-token", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_added_variable_that_would_replace_the_allowlist_or_breaks_a_rule_is_refused_before_anything_starts()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        LaunchRequest good = ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), ProbeToolchain.ProbePath, "env");
        // The grant launches its own checks; a refused launch adds nothing to them.
        int launchedBefore = Launches(await WorkspaceEventsAsync(fixture, grant));
        Dictionary<string, string>[] refused =
        [
            new(StringComparer.Ordinal) { ["PATH"] = @"C:\evil" },
            new(StringComparer.Ordinal) { ["path"] = @"C:\evil" },
            new(StringComparer.Ordinal) { ["Temp"] = @"C:\evil" },
            new(StringComparer.Ordinal) { ["node_disable_compile_cache"] = "0" },
            new(StringComparer.Ordinal) { ["AG1S_TIER"] = "T4" },
            new(StringComparer.Ordinal) { ["ag1s_other"] = "x" },
            new(StringComparer.Ordinal) { ["1BAD"] = "x" },
            new(StringComparer.Ordinal) { ["BAD-NAME"] = "x" },
            new(StringComparer.Ordinal) { ["BAD=NAME"] = "x" },
            new(StringComparer.Ordinal) { [string.Empty] = "x" },
            new(StringComparer.Ordinal) { [new string('N', 65)] = "x" },
            new(StringComparer.Ordinal) { ["NUL"] = "a\0b" },
            new(StringComparer.Ordinal) { ["BIG"] = new string('v', 8193) },
            Enumerable.Range(0, 33).ToDictionary(static n => "V" + n.ToString(System.Globalization.CultureInfo.InvariantCulture), static _ => "x", StringComparer.Ordinal),
        ];

        foreach (Dictionary<string, string> variables in refused)
        {
            ContainmentException error = await Assert.ThrowsAsync<ContainmentException>(async () => await fixture.RunAsync(good with { Variables = variables }));
            Assert.True(ErrorCodes.LaunchRequestInvalid == error.Code, $"{string.Join(',', variables.Keys)}: {error.Code} {error.Message}");
        }

        Assert.Equal(launchedBefore, Launches(await WorkspaceEventsAsync(fixture, grant)));
        RunResult allowed = await fixture.RunAsync(good with { Variables = new Dictionary<string, string>(StringComparer.Ordinal) { [new string('N', 64)] = "x" } });
        Assert.True(allowed.Exit.ExitCode == 0, allowed.Error);
    }

    [Fact]
    public async Task A_session_keeps_one_scratch_directory_per_container_and_belongs_to_one_workspace()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant first = await fixture.GrantWorkspaceAsync("first");
        WorkspaceGrant second = await fixture.GrantWorkspaceAsync("second");
        SessionId session = fixture.NewSession();

        await fixture.RunAsync(ContainmentFixture.Request(first, ContainmentTier.Write, session, "cmd.exe", "/c", "echo kept> kept.txt"));
        RunResult again = await fixture.RunAsync(ContainmentFixture.Request(first, ContainmentTier.Write, session, "cmd.exe", "/c", "type kept.txt"));
        ContainmentException other = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.RunAsync(ContainmentFixture.Request(second, ContainmentTier.ReadOnly, session, "cmd.exe", "/c", "ver")));

        Assert.Contains("kept", again.Output, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.LaunchRequestInvalid, other.Code);
    }

    private static int Launches(IReadOnlyList<JournalEvent> events) =>
        events.Count(static stored => string.Equals(stored.Type, EventTypes.ContainmentLaunched, StringComparison.Ordinal));

    /// <summary>The events of the workspace's stream, where every launch into it is recorded.</summary>
    private static async Task<IReadOnlyList<JournalEvent>> WorkspaceEventsAsync(ContainmentFixture fixture, WorkspaceGrant grant)
    {
        await using JournalReader reader = fixture.Journal.OpenReader();
        return await reader.ReadStreamAsync(StreamId.ForWorkspace(grant.WorkspaceId), new StreamVersion(0), JournalReader.MaxPageSize, TestContext.Current.CancellationToken);
    }
}
