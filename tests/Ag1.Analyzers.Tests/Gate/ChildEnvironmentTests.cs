using Ag1.Gate;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>Rule 4 of design spec §9.0: gate steps run offline, quietly, and without anything that looks like a credential.</summary>
public sealed class ChildEnvironmentTests
{
    private static readonly Dictionary<string, string> Parent = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PATH"] = @"C:\Windows\System32",
        ["ProgramFiles(x86)"] = @"C:\Program Files (x86)",
        ["SystemRoot"] = @"C:\Windows",
        ["ANTHROPIC_API_KEY"] = "value-that-must-not-leak-1",
        ["GITHUB_TOKEN"] = "value-that-must-not-leak-2",
        ["Client_Secret"] = "value-that-must-not-leak-3",
        ["db_password"] = "value-that-must-not-leak-4",
        ["keyboard_layout"] = "value-that-must-not-leak-5",
        ["HARMLESS"] = "kept",
    };

    [Fact]
    public void Variables_that_look_like_credentials_are_removed()
    {
        Dictionary<string, string> child = ChildEnvironment.Build(Parent, @"C:\repo");

        Assert.DoesNotContain(child.Keys, static name => ChildEnvironment.LooksLikeSecret(name));
        Assert.DoesNotContain(child.Values, static value => value.StartsWith("value-that-must-not-leak", StringComparison.Ordinal));
        Assert.Equal("kept", child["HARMLESS"]);
        Assert.Equal(@"C:\Windows", child["SystemRoot"]);
    }

    [Fact]
    public void Git_overrides_are_dropped_as_a_group_including_values_and_the_callers_working_tree()
    {
        var parent = new Dictionary<string, string>(Parent, StringComparer.OrdinalIgnoreCase)
        {
            ["GIT_CONFIG_COUNT"] = "1",
            ["GIT_CONFIG_KEY_0"] = "extraHeader",
            ["git_config_value_0"] = "value-that-must-not-leak",
            ["GIT_CONFIG_PARAMETERS"] = "value-that-must-not-leak",
            ["GIT_DIR"] = "personal",
            ["GIT_WORK_TREE"] = "personal",
            ["GH_CONFIG_DIR"] = "personal",
            ["GIT_TERMINAL_PROMPT"] = "1",
        };
        Dictionary<string, string> child = ChildEnvironment.Build(parent, @"C:\repo");
        Assert.DoesNotContain(child.Keys, static name => name.StartsWith("GIT_CONFIG_", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(child.Values, static value => value.Contains("must-not-leak", StringComparison.Ordinal));
        Assert.DoesNotContain("personal", child.Values, StringComparer.Ordinal);
        Assert.Equal("0", child["GIT_TERMINAL_PROMPT"]);
        Assert.Equal("Never", child["GCM_INTERACTIVE"]);
    }

    [Theory]
    [InlineData("MY_CREDENTIAL", true)]
    [InlineData("DbConnectionString", true)]
    [InlineData("API_KEY", true)]
    [InlineData("apikey", true)]
    [InlineData("MyToken", true)]
    [InlineData("SECRET_SAUCE", true)]
    [InlineData("PASSWORD", true)]
    [InlineData("PATH", false)]
    [InlineData("DOTNET_ROOT", false)]
    public void The_marker_check_ignores_case(string name, bool secret) =>
        Assert.Equal(secret, ChildEnvironment.LooksLikeSecret(name));

    [Fact]
    public void The_child_is_offline_quiet_and_restores_only_from_the_empty_feed()
    {
        Dictionary<string, string> child = ChildEnvironment.Build(Parent, @"C:\repo");

        Assert.Equal("1", child["AG1S_OFFLINE"]);
        Assert.Equal("1", child["AG1S_GATE_RUN"]);
        Assert.Equal("1", child["DOTNET_NOLOGO"]);
        Assert.Equal("1", child["DOTNET_CLI_TELEMETRY_OPTOUT"]);
        Assert.Equal(@"C:\repo\build\offline-feed", child["RestoreSources"]);
        Assert.Equal("true", child["RestoreLockedMode"]);
        Assert.Equal(@"C:\repo\artifacts\offline-http-cache", child["NUGET_HTTP_CACHE_PATH"]);
        Assert.Equal("http://127.0.0.1:9", child["HTTP_PROXY"]);
        Assert.Equal(ChildEnvironment.DeadProxy, child["HTTPS_PROXY"]);
        Assert.Equal(ChildEnvironment.DeadProxy, child["ALL_PROXY"]);
        Assert.Equal("localhost,127.0.0.1,::1", child["NO_PROXY"]);
        Assert.StartsWith(@"C:\Program Files (x86)\Microsoft Visual Studio\Installer;", child["PATH"], StringComparison.Ordinal);
        Assert.EndsWith(@"C:\Windows\System32", child["PATH"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_real_child_process_sees_the_scrubbed_environment_and_nothing_else()
    {
        using var fixture = new GateFixture();
        var process = new ChildProcess(ChildEnvironment.Build(Parent, fixture.Root), fixture.Root);

        CommandResult result = await process.RunAsync(
            new CommandSpec("cmd", ["/c", "set"], "set"),
            Path.Combine(fixture.Root, "set.log"),
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("AG1S_OFFLINE=1", result.Output, StringComparison.Ordinal);
        Assert.Contains("HARMLESS=kept", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("value-that-must-not-leak", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("ANTHROPIC_API_KEY", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(result.Output, await File.ReadAllTextAsync(result.OutputFile, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_gates_own_environment_is_read_as_a_dictionary()
    {
        Dictionary<string, string> current = ChildEnvironment.Current();

        Assert.True(current.ContainsKey("PATH"));
        Assert.True(current.ContainsKey("path"));
    }
}
