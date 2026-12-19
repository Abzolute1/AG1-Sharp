using Ag1.Gate;
using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

public sealed class TestStepTests
{
    [Theory]
    [InlineData("Ag1.Cli.Tests", 15, true)]
    [InlineData("Ag1.Kernel.Tests", 60, true)]
    [InlineData("Ag1.Host.Tests", 40, true)]
    [InlineData("Ag1.Desktop.UiTests", 110, false)]
    [InlineData("Ag1.Setup.UiTests", 35, false)]
    [InlineData("Ag1.Scenarios.Tests", 40, false)]
    [InlineData("Ag1.Future.Tests", 40, true)]
    public void A_suite_timeout_allows_the_test_runner_to_write_its_report_before_the_process_limit(string project, int minutes, bool coverage)
    {
        using var fixture = new GateFixture();
        var step = new TestStep("G5", project, project, coverage, "--filter-class", "Sample.Cases")
        {
            Environment = static _ => new Dictionary<string, string>(StringComparer.Ordinal) { ["SAMPLE"] = "true" },
        };

        CommandSpec command = step.BuildCommand(fixture.NewContext());

        Assert.Equal(TimeSpan.FromMinutes(minutes + 5), command.Timeout);
        Assert.Contains($"--timeout {minutes}m --long-running 120 --no-ansi", command.Display, StringComparison.Ordinal);
        Assert.Contains("--filter-class Sample.Cases", command.Display, StringComparison.Ordinal);
        Assert.Equal(coverage, command.Arguments.Contains("--coverage", StringComparer.Ordinal));
        Assert.Equal("true", command.Environment!["SAMPLE"]);
    }

    [Fact]
    public void Only_desktop_tests_need_a_temporary_directory_on_the_checkout_volume()
    {
        using var fixture = new GateFixture();
        var step = new TestStep("G5", "Ag1.Desktop.UiTests", "screens", coverage: false)
        {
            Environment = static _ => new Dictionary<string, string>(StringComparer.Ordinal) { ["SCREEN"] = "path" },
        };
        GateContext context = fixture.NewContext();
        string other = fixture.Root.StartsWith("D:", StringComparison.OrdinalIgnoreCase) ? @"C:\Temp" : @"D:\Temp";

        Assert.False(step.BuildCommand(context, fixture.Root).Environment!.ContainsKey("TEMP"));
        IReadOnlyDictionary<string, string> changes = step.BuildCommand(context, other).Environment!;
        Assert.Equal("path", changes["SCREEN"]);
        Assert.Equal(changes["TEMP"], changes["TMP"], StringComparer.Ordinal);
        Assert.True(Directory.Exists(changes["TEMP"]));
        Assert.StartsWith(context.GateDirectory + Path.DirectorySeparatorChar, changes["TEMP"], StringComparison.OrdinalIgnoreCase);
        Assert.Null(new TestStep("G5", "Ag1.Security.Windows.Tests", "permissions", true).BuildCommand(context, other).Environment);
    }
}
