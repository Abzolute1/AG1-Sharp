using System.Text.Json;
using Ag1.Gate;
using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

public sealed class GateIsolationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Cleanup_targets_only_the_two_names_created_by_its_own_install()
    {
        var scope = new InstallCredentialScope(@"C:\test\AG1\Data\");
        Assert.True(scope.IsTestTarget("AG1Sharp/749fef83/provider/install-test"));
        Assert.True(scope.IsTestTarget("AG1Sharp/749fef83/install/fingerprint-key"));
        Assert.False(scope.IsTestTarget("AG1Sharp/749fef83/provider/personal"));
        Assert.False(scope.IsTestTarget("AG1Sharp/749fef83/provider/install-test-old"));
        Assert.False(scope.IsTestTarget("AG1Sharp/749fef83f/provider/install-test"));
        Assert.False(scope.IsTestTarget("AG1Sharp/aabbccdd/provider/install-test"));
        Assert.False(scope.IsTestTarget("Other/749fef83/provider/install-test"));
        Assert.True(scope.Contains("AG1Sharp/749FEF83/provider/personal"));
    }

    [Fact]
    public async Task Inventory_output_is_available_to_the_check_but_absent_from_the_log_and_report()
    {
        using var fixture = new GateFixture();
        GateContext context = fixture.NewContext();
        var command = new CommandSpec("dotnet", ["--version"], "inventory") { OmitOutputFromLog = true };
        CommandResult result = await context.RunAsync(command, Ct);
        Assert.Equal(0, result.ExitCode);
        Assert.NotEmpty(result.Output);
        Assert.Equal("Inventory omitted.\n", await File.ReadAllTextAsync(result.OutputFile, Ct));
        Assert.Empty(Assert.Single(context.TakeCommands()).Output);
    }

    [Fact]
    public void A_preexisting_item_still_blocks_release_and_reports_the_delta_without_its_name()
    {
        var clean = new CommandResult("test", 0, TimeSpan.Zero, "check", "0 profiles");
        CommandResult before = clean with { ExitCode = 3, Output = "found profile private\nfound credential old\n2 items found" };
        CommandResult after = clean with { ExitCode = 3, Output = "found credential new\nfound profile private\n2 items found" };
        Assert.Null(ProbeMatrixStep.InventoryProblem(clean, clean));
        Assert.Contains("2 pre-existing items, 0 added and 0 removed", ProbeMatrixStep.InventoryProblem(before, before), StringComparison.Ordinal);
        Assert.Contains("2 pre-existing items, 1 added and 1 removed", ProbeMatrixStep.InventoryProblem(before, after), StringComparison.Ordinal);
        Assert.DoesNotContain("private", ProbeMatrixStep.InventoryProblem(before, after), StringComparison.Ordinal);
        Assert.NotNull(ProbeMatrixStep.InventoryProblem(clean, before));
        Assert.NotNull(ProbeMatrixStep.InventoryProblem(before, clean));
        Assert.NotNull(ProbeMatrixStep.InventoryProblem(clean with { ExitCode = 1 }, clean));
    }

    [Fact]
    public async Task Diagnostics_after_a_failed_suite_preserve_the_failure_and_do_not_package()
    {
        using var fixture = new GateFixture();
        FakeStep later = FakeStep.Passing("G6");
        PhaseRegistry registry = new PhaseRegistry().Add("P8", () => [FakeStep.Failing("G5"), later, new ReleasePackageStep(), new ReportStep()]);

        int exit = await fixture.NewRunner(registry).RunAsync("P8", release: true, keepGoing: true, Ct);

        Assert.Equal(GateRunner.ExitFailed, exit);
        Assert.True(later.Ran);
        using JsonDocument report = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(fixture.Root, "artifacts", "gates", "P8", "gate-report.json"), Ct));
        Assert.False(report.RootElement.GetProperty("passed").GetBoolean());
        Assert.Equal(3, report.RootElement.GetProperty("steps").GetArrayLength());
        Assert.DoesNotContain("G13", fixture.Log.ToString(), StringComparison.Ordinal);
        Assert.Contains("G10", fixture.Log.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Diagnostics_still_stop_on_a_broken_build()
    {
        using var fixture = new GateFixture();
        FakeStep never = FakeStep.Passing("G5");
        PhaseRegistry registry = new PhaseRegistry().Add("P1", () => [FakeStep.Failing("G2"), never]);

        Assert.Equal(GateRunner.ExitFailed, await fixture.NewRunner(registry).RunAsync("P1", release: false, keepGoing: true, Ct));
        Assert.False(never.Ran);
    }
}
