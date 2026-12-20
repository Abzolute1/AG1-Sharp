using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Ag1.Gate.Steps;

/// <summary>
/// The hosted Windows 11 runner emulates the x64 app and keeps a system surface above test windows. The same workflow
/// runs keyboard input, the painted-screen isolation control and both independent cold-start measurements on native
/// x64. Import only the exact reports of that required job, before running any
/// other steps. Regular developer gates always run the complete UI suite in place.
/// </summary>
internal sealed class NativeDesktop
{
    public const string Project = "Ag1.Desktop.UiTests";
    public const string KeyboardClass = Project + ".Accessibility.KeyboardTests";
    public const string SecurityProject = "Ag1.Security.Windows.Tests";
    private const string ScreenClass = SecurityProject + ".Launcher.ScreenTests";
    public const string PaintedControl = ScreenClass + ".A_contained_process_reads_nothing_of_the_painted_screen_that_the_user_reads";
    private const string Startup = PhaseRegistry.ColdStartClass + ".The_first_window_opens_within_1500_ms_at_the_median_of_five_launches";
    private const string Median = "desktop_cold_start_median_ms";
    private const string Samples = "desktop_cold_start_runs_ms";
    // Both runners and the TRX verifier use the same list. Match theory rows independently:
    // a duplicate of one theme must never stand in for another. Keep future tests on Windows 11.
    internal static IReadOnlyList<string> KeyboardCases { get; } = ReadCases();

    internal static IReadOnlyList<string> KeyboardMethods { get; } = KeyboardCases
        .Select(static test => test.Split('(')[0]).Distinct(StringComparer.Ordinal).ToArray();

    private static string[] ReadCases()
    {
        using Stream stream = typeof(NativeDesktop).Assembly.GetManifestResourceStream("NativeKeyboardCases.txt")
            ?? throw new InvalidDataException("Missing native keyboard test list.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        string[] names = reader.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0 || names.Distinct(StringComparer.Ordinal).Count() != names.Length)
        {
            throw new InvalidDataException("Missing or duplicate keyboard tests.");
        }

        return [.. names.Select(static name => Project + "." + name)];
    }

    private readonly Measurement _startup;
    private readonly Measurement _exam;

    private NativeDesktop(TestRunSummary keyboard, TestRunSummary screen, Measurement startup, Measurement exam)
    {
        Keyboard = keyboard;
        Screen = screen;
        _startup = startup;
        _exam = exam;
    }

    public TestRunSummary Keyboard { get; }

    public TestRunSummary Screen { get; }

    /// <summary>Only the temporary hosted P8 account can consume the required upstream job.</summary>
    public static NativeDesktop? ForGate(string root, string phase)
    {
        string? proof = Environment.GetEnvironmentVariable("AG1S_DESKTOP_EVIDENCE");
        if (string.IsNullOrEmpty(proof))
        {
            return null;
        }

        if (phase is not "P8" || RuntimeInformation.OSArchitecture != Architecture.Arm64 ||
            !Environment.UserName.StartsWith("ag1ci", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Native desktop evidence is only valid on the hosted Windows 11 ARM64 runner.");
        }

        string version = typeof(NativeDesktop).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;
        return Read(root, proof, version.Split('+')[^1]);
    }

    /// <summary>Validate the workflow output against the checkout and each uploaded file.</summary>
    internal static NativeDesktop Read(string root, string proof, string revision)
    {
        string[] parts = proof.Split('.');
        if (parts.Length != 8 || !ulong.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out ulong run) || run == 0 ||
            revision.Length != 40 || !revision.All(char.IsAsciiHexDigit) || !string.Equals(parts[1], revision, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The native desktop job does not match this revision.");
        }

        byte[] Checked(string name, int index)
        {
            string path = Path.Combine(root, "artifacts", "native-desktop", name);
            if (new FileInfo(path).Length is <= 0 or > 4_194_304)
            {
                throw new InvalidDataException($"Unexpected native report size for {name}.");
            }

            byte[] data = File.ReadAllBytes(path);
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(data)), parts[index], StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Native report digest mismatch for {name}.");
            }

            return data;
        }

        var runs = new HashSet<Guid>();
        TestRunSummary Results(string name, int index, string suite, params string[] expected)
        {
            using var content = new MemoryStream(Checked(name, index));
            XDocument xml = XDocument.Load(content);
            TestRunSummary summary = TestStep.ReadCounters(suite is ScreenClass ? SecurityProject : Project, xml);
            XElement[] cases = [.. xml.Descendants().Where(static element => element.Name.LocalName is "UnitTestResult")];
            string[] names = [.. cases.Select(static item => item.Attribute("testName")?.Value ?? string.Empty)];
            if (!Guid.TryParse(xml.Root?.Attribute("id")?.Value, out Guid id) || id == Guid.Empty || !runs.Add(id) ||
                summary.Total != cases.Length || summary.Passed != summary.Total || summary.Failed != 0 || summary.Skipped != 0 ||
                cases.Any(static item => item.Attribute("outcome")?.Value is not "Passed") ||
                names.Any(test => !test.StartsWith(suite + ".", StringComparison.Ordinal)) ||
                names.Length != expected.Length || expected.Except(names, StringComparer.Ordinal).Any())
            {
                throw new InvalidDataException($"Incomplete, duplicate or failing native desktop run in {name}.");
            }

            return summary;
        }

        TestRunSummary keyboard = Results("keyboard.trx", 2, Project, [.. KeyboardCases]);
        Measurement startup = Measure(Results("cold-start.trx", 3, PhaseRegistry.ColdStartClass, Startup), Checked("cold-start.txt", 4));
        Measurement exam = Measure(Results("exam.trx", 5, PhaseRegistry.ColdStartClass, Startup), Checked("exam.txt", 6));
        TestRunSummary screen = Results("screen.trx", 7, ScreenClass, PaintedControl);
        if (screen.Total != 1)
        {
            throw new InvalidDataException("Expected one native screen isolation test.");
        }

        return new NativeDesktop(keyboard, screen, startup, exam);
    }

    /// <summary>Record G7 and EX-D4 independently, preserving the exit report's original G7 budget names.</summary>
    public StepVerdict Record(GateContext context, bool exam)
    {
        Measurement result = exam ? _exam : _startup;
        string prefix = exam ? "exam_" : string.Empty;
        context.TestRuns.Add(result.Run);
        context.Measurements.Add(prefix + Median, result.Median);
        context.Measurements.Add(prefix + Samples, result.Samples);
        return StepVerdict.Pass($"native x64 median {result.Median} ms, five launches");
    }

    private static Measurement Measure(TestRunSummary run, byte[] data)
    {
        string[] lines = Encoding.UTF8.GetString(data).ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != 2 || !lines[0].StartsWith(Median + "=", StringComparison.Ordinal) || !lines[1].StartsWith(Samples + "=", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Missing native desktop measurements.");
        }

        string median = lines[0][(Median.Length + 1)..];
        string samples = lines[1][(Samples.Length + 1)..];
        static decimal Parse(string value) => decimal.Parse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        decimal[] times = [.. samples.Split(';').Select(Parse).Order()];
        if (times.Length != 5 || times[0] <= 0 || times[2] != Parse(median) || times[2] > 1_500)
        {
            throw new InvalidDataException("Invalid or over-budget native desktop cold start.");
        }

        return new Measurement(run, median, samples);
    }

    private sealed record Measurement(TestRunSummary Run, string Median, string Samples);
}
