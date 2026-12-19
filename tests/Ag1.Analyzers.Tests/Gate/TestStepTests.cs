using System.Xml.Linq;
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
        Assert.Contains($"--timeout {minutes}m --long-running 120 --no-ansi --output Detailed", command.Display, StringComparison.Ordinal);
        Assert.Contains("--filter-class Sample.Cases", command.Display, StringComparison.Ordinal);
        Assert.Equal(coverage, command.Arguments.Contains("--coverage", StringComparer.Ordinal));
        Assert.Equal("true", command.Environment!["SAMPLE"]);
    }

    [Fact]
    public void The_UI_rig_keeps_the_test_accounts_private_temporary_directories()
    {
        using var fixture = new GateFixture();
        var step = new TestStep("G5", "Ag1.Desktop.UiTests", "screens", coverage: false)
        {
            Environment = static _ => new Dictionary<string, string>(StringComparer.Ordinal) { ["SCREEN"] = "path" },
        };
        GateContext context = fixture.NewContext();
        IReadOnlyDictionary<string, string> changes = step.BuildCommand(context).Environment!;
        Assert.Equal("path", changes["SCREEN"]);
        Assert.DoesNotContain("TEMP", changes.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("TMP", changes.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Null(new TestStep("G5", "Ag1.Security.Windows.Tests", "permissions", true).BuildCommand(context).Environment);
    }

    [Fact]
    public void Timeout_progress_keeps_only_the_last_three_completed_cases_in_this_suite_without_arguments()
    {
        var step = new TestStep("G5", "Ag1.Host.Tests", "host", true);
        string output = """
            passed Ag1.Host.Tests.IPC.Old (3ms)
            failed Ag1.Host.Tests.Service.Broken(secret: "private") (10s)
            passed Ag1.Host.Tests.Images.Loaded (1s)
            skipped Ag1.Host.Tests.Models.Offline (80ms)
              from D:\private\repo\Ag1.Host.Tests.dll
            passed Ag1.Other.Tests.Outside (2ms)
            passed Ag1.Host.Tests.Unrelated\path
            """;

        Assert.Equal(" Last completed: Ag1.Host.Tests.Service.Broken, Ag1.Host.Tests.Images.Loaded, Ag1.Host.Tests.Models.Offline.", step.LastCompleted(output));
        Assert.Equal(" No completed cases were reported.", step.LastCompleted("Starting Ag1.Host.Tests\n"));
    }

    [Fact]
    public void A_failed_case_reports_the_first_application_frame_only_without_captured_values_or_paths()
    {
        var report = XDocument.Parse("""
            <TestRun xmlns="urn:sample">
              <UnitTestResult outcome="Failed" testName="Ag1.Host.Tests.Profiles.Owner(case: 'private')">
                <Output><ErrorInfo>
                  <Message>private</Message>
                  <StackTrace>   at System.ThrowHelper.Failed() in C:\private\Other.cs:line 3
               at Ag1.Host.Validate.Length(String folder) in C:\private\Validate.cs:line 41
               at Ag1.Host.Tests.Profiles.Owner(String name) in C:\private\Owner.cs:line 3</StackTrace>
                </ErrorInfo></Output>
              </UnitTestResult>
              <UnitTestResult outcome="Passed" testName="Ag1.Host.Tests.Also.Private" />
              <UnitTestResult outcome="Error" testName="Ag1.Host.Tests.Errors.Offline">
                <Output><ErrorInfo><StackTrace>   at Ag1.Other.Code() in C:\private.cs:line 22 private</StackTrace></ErrorInfo></Output>
              </UnitTestResult>
              <UnitTestResult outcome="Timeout" testName="Ag1.Host.Tests.Timing.Slow" />
              <UnitTestResult outcome="Aborted" testName="unrelated" />
            </TestRun>
            """);

        Assert.Equal(" Cases: Ag1.Host.Tests.Profiles.Owner (Ag1.Host.Validate.Length line 41), Ag1.Host.Tests.Errors.Offline, Ag1.Host.Tests.Timing.Slow", TestStep.FailedCases(report));
    }
}
