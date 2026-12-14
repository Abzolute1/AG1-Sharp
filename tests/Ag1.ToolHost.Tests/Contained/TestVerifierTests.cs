using Ag1.Domain.Containment;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// Audit 2026-12-02, W: the .NET test verifier works in a real write-tier container. It builds in one MSBuild process and runs
/// each test application directly, since <c>dotnet test</c> needs a named pipe no container can create; a project only VSTest
/// can run is named with the reason, and the check fails rather than pass on tests it did not run.
/// </summary>
public sealed class TestVerifierTests
{
    private const string Check = """{"verifier":"dotnet","kind":"test","program":"dotnet.exe","arguments":["build","--nologo","-v","q","-m:1","-p:Ag1RunTestApplications=true"]}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_dotnet_test_verifier_runs_each_test_application_in_the_sandbox_and_names_a_vstest_project_it_cannot_run()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        FixtureSolution.Write(grant.RootPath);
        string cache = fixture.NewDirectory("nuget-packages");
        Assert.True(await FixtureSolution.FillCacheAsync(grant.RootPath, cache), "The machine's package cache lacks the fixture's packages.");
        await fixture.Store.GrantToolchainAsync(grant.WorkspaceId, FixtureSolution.Sdk, Ct);
        await fixture.Store.GrantToolchainAsync(grant.WorkspaceId, cache, Ct);
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(
            fixture, grant, ContainmentTier.Write, [.. ToolBench.Interpreters, ToolBench.Identify("program:dotnet.exe", Path.Combine(FixtureSolution.Sdk, "dotnet.exe"))]);

        ToolRun passed = await toolHost.Host.ExecuteAsync("check", Check, 600_000);
        await File.WriteAllTextAsync(
            Path.Combine(Directory.CreateDirectory(Path.Combine(grant.RootPath, "Legacy.Tests")).FullName, "Legacy.Tests.csproj"),
            """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.0.0" /></ItemGroup></Project>""",
            Ct);
        ToolRun refused = await toolHost.Host.ExecuteAsync("check", Check, 600_000);

        string tail = passed.Data<ShellData>().Tail;
        Assert.True((passed.Status, passed.ExitCode) == (ToolStatus.Succeeded, 0), tail);
        Assert.Contains("Total: 2, Errors: 0, Failed: 0", tail, StringComparison.Ordinal);
        Assert.NotEqual(0, refused.ExitCode);
        Assert.Contains(@"Legacy.Tests\Legacy.Tests.csproj runs only under VSTest", refused.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Contains("Total: 2, Errors: 0, Failed: 0", refused.Data<ShellData>().Tail, StringComparison.Ordinal);
    }
}
