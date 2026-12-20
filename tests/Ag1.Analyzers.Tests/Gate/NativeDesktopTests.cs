using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Ag1.Gate;
using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

public sealed class NativeDesktopTests
{
    private const string Commit = "abcdeabcdeabcdeabcdeabcdeabcdeabcdeabcde";
    private const string First = "desktop_cold_start_median_ms=1350.5\ndesktop_cold_start_runs_ms=990.0;1270.1;1350.5;1570.3;2000.0\n";
    private const string Second = "desktop_cold_start_median_ms=1500.0\ndesktop_cold_start_runs_ms=1440.5;1450.0;1500.0;1540.0;1630.0\n";
    private const string Tab = NativeDesktop.KeyboardClass + ".Tab_goes_through_the_main_regions_controls_and_F6_moves_between_the_regions";
    private const string Settings = NativeDesktop.KeyboardClass + ".Settings_opens_and_closes_from_the_keyboard_alone";
    private const string Cold = PhaseRegistry.ColdStartClass + ".The_first_window_opens_within_1500_ms_at_the_median_of_five_launches";

    [Fact]
    public async Task Only_the_matching_P8_steps_consume_the_native_reports_and_the_exam_records_its_own_five_launches()
    {
        using var fixture = new GateFixture();
        NativeDesktop native = NativeDesktop.Read(fixture.Root, Write(fixture), Commit);
        var context = new GateContext(fixture.Root, "P8", true, fixture.Process) { Desktop = native };
        Assert.Equal(12, native.Keyboard.Passed);
        Assert.Equal(11, NativeDesktop.KeyboardMethods.Count);
        Assert.Contains(Tab, NativeDesktop.KeyboardCases, StringComparer.Ordinal);
        Assert.Contains(Settings, NativeDesktop.KeyboardCases, StringComparer.Ordinal);
        Assert.Equal(1, native.Screen.Passed);
        TestStep security = Assert.IsType<TestStep>(Assert.Single(PhaseRegistry.CreateDefault().StepsFor("P8"),
            static step => step.Title is "tests Ag1.Security.Windows.Tests"));
        Assert.DoesNotContain("--filter-not-method", security.BuildCommand(fixture.NewContext("P8")).Display, StringComparison.Ordinal);
        Assert.Contains("--filter-not-method " + NativeDesktop.PaintedControl, security.BuildCommand(context).Display, StringComparison.Ordinal);
        Assert.DoesNotContain("--filter-not-class", security.BuildCommand(context).Display, StringComparison.Ordinal);
        TestStep suite = Assert.IsType<TestStep>(Assert.Single(PhaseRegistry.CreateDefault().StepsFor("P8"),
            static step => step.Title is "tests Ag1.Desktop.UiTests"));
        string here = suite.BuildCommand(fixture.NewContext("P8")).Display;
        Assert.Contains("--filter-not-class " + PhaseRegistry.ColdStartClass, here, StringComparison.Ordinal);
        Assert.DoesNotContain(NativeDesktop.KeyboardClass, here, StringComparison.Ordinal);
        string hosted = suite.BuildCommand(context).Display;
        Assert.DoesNotContain("--filter-not-class " + NativeDesktop.KeyboardClass, hosted, StringComparison.Ordinal);
        foreach (string method in NativeDesktop.KeyboardMethods)
        {
            Assert.Contains("--filter-not-method " + method, hosted, StringComparison.Ordinal);
            Assert.DoesNotContain(method, here, StringComparison.Ordinal);
        }

        Assert.Contains("--filter-not-class " + PhaseRegistry.ColdStartClass, hosted, StringComparison.Ordinal);
        var tree = new TestStep("G12", NativeDesktop.Project, "exam-d5", false, "--filter-class", NativeDesktop.Project + ".Accessibility.AutomationTreeTests");
        Assert.DoesNotContain("--filter-not-class", tree.BuildCommand(context).Display, StringComparison.Ordinal);

        foreach (string step in new[] { "G7", "G12" })
        {
            var cold = new TestStep(step, NativeDesktop.Project, "startup", false, "--filter-class", PhaseRegistry.ColdStartClass);
            Assert.True((await cold.RunAsync(context, TestContext.Current.CancellationToken)).Passed);
        }

        Assert.Equal(2, context.TestRuns.Count);
        Assert.Equal("1350.5", context.Measurements["desktop_cold_start_median_ms"]);
        Assert.Equal("1500.0", context.Measurements["exam_desktop_cold_start_median_ms"]);
        Assert.Empty(context.TakeCommands());
    }

    [Theory]
    [InlineData("other-checkout")]
    [InlineData("changed")]
    [InlineData("duplicate")]
    [InlineData("skipped")]
    [InlineData("missing-keyboard-case")]
    [InlineData("extra-keyboard-case")]
    [InlineData("repeated-keyboard-case")]
    [InlineData("unrelated-keyboard-case")]
    [InlineData("wrong-screen")]
    [InlineData("skipped-screen")]
    [InlineData("duplicated-screen")]
    [InlineData("changed-screen")]
    [InlineData("wrong-class")]
    [InlineData("over-budget")]
    [InlineData("wrong-median")]
    [InlineData("missing-run")]
    [InlineData("missing-sample")]
    public void Incorrect_or_incomplete_reports_cannot_replace_local_measurements(string fault)
    {
        using var fixture = new GateFixture();
        string proof = Write(fixture, fault);
        if (fault is "changed")
        {
            fixture.Write("artifacts/native-desktop/keyboard.trx", "other");
        }

        if (fault is "changed-screen")
        {
            fixture.Write("artifacts/native-desktop/screen.trx", "other");
        }

        string revision = fault is "other-checkout" ? new string('a', 40) : Commit;
        Assert.Throws<InvalidDataException>(() => NativeDesktop.Read(fixture.Root, proof, revision));
    }

    private static string Write(GateFixture fixture, string? fault = null)
    {
        static string Trx(int id, bool skipped, params string[] tests) =>
            new XElement("TestRun", new XAttribute("id", $"00000000-0000-0000-0000-00000000000{id}"),
                new XElement("Counters", new XAttribute("total", tests.Length), new XAttribute("passed", tests.Length)),
                tests.Select(name => new XElement("UnitTestResult", new XAttribute("testName", name), new XAttribute("outcome", skipped ? "NotExecuted" : "Passed")))).ToString();

        string Save(string file, string data)
        {
            fixture.Write("artifacts/native-desktop/" + file, data);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data)));
        }

        string exam = fault switch
        {
            "over-budget" => Second.Replace("1500.0", "1500.1", StringComparison.Ordinal),
            "wrong-median" => Second.Replace("ms=1500.0\n", "ms=1000.0\n", StringComparison.Ordinal),
            "missing-sample" => Second.Replace(";1630.0", string.Empty, StringComparison.Ordinal),
            _ => Second,
        };
        string screen = fault switch
        {
            "wrong-screen" => Trx(4, false, NativeDesktop.PaintedControl + "_other"),
            "skipped-screen" => Trx(4, true, NativeDesktop.PaintedControl),
            "duplicated-screen" => Trx(4, false, NativeDesktop.PaintedControl, NativeDesktop.PaintedControl),
            _ => Trx(4, false, NativeDesktop.PaintedControl),
        };
        string[] keyboard = [.. NativeDesktop.KeyboardCases];
        switch (fault)
        {
            case "missing-keyboard-case": keyboard = keyboard[..^1]; break;
            case "extra-keyboard-case": keyboard = [.. keyboard, Settings]; break;
            case "repeated-keyboard-case": keyboard[^1] = Tab; break;
            case "unrelated-keyboard-case": keyboard[^1] = NativeDesktop.Project + ".Other"; break;
        }

        return string.Join('.', fault is "missing-run" ? "0" : "118", Commit,
            Save("keyboard.trx", Trx(1, fault is "skipped", keyboard)),
            Save("cold-start.trx", Trx(2, false, Cold)), Save("cold-start.txt", First),
            Save("exam.trx", Trx(fault is "duplicate" ? 2 : 3, false, fault is "wrong-class" ? Tab : Cold)), Save("exam.txt", exam), Save("screen.trx", screen));
    }
}
