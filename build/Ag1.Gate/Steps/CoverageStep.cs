using System.Globalization;
using System.Xml.Linq;

namespace Ag1.Gate.Steps;

/// <summary>
/// G9: per-assembly line coverage against the phase's thresholds (design spec AC-1.23). The cobertura reports
/// of all test projects are merged line by line, so a line counts as covered when any suite ran it. Every line
/// the reports list is counted, including source-generated code: nothing is excluded to reach a threshold.
/// </summary>
internal sealed class CoverageStep : GateStep
{
    private readonly IReadOnlyDictionary<string, double> _thresholds;

    /// <summary>Creates the step for one phase's thresholds.</summary>
    /// <param name="thresholds">Minimum line coverage in percent, by assembly name.</param>
    public CoverageStep(IReadOnlyDictionary<string, double> thresholds) => _thresholds = thresholds;

    public override string Id => "G9";

    public override string Title => "coverage";

    public override Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        string tests = Path.Combine(context.GateDirectory, "tests");
        string[] reports = Directory.Exists(tests)
            ? [.. Directory.EnumerateDirectories(tests).SelectMany(static directory => Directory.EnumerateFiles(directory, "*.cobertura.xml"))]
            : [];
        if (reports.Length == 0)
        {
            return Task.FromResult(StepVerdict.Fail("no cobertura report was produced"));
        }

        IReadOnlyDictionary<string, double> coverage = Merge(reports);
        var shortfalls = new List<string>();
        foreach (KeyValuePair<string, double> threshold in _thresholds.OrderBy(static t => t.Key, StringComparer.Ordinal))
        {
            if (!coverage.TryGetValue(threshold.Key, out double actual))
            {
                shortfalls.Add($"{threshold.Key} has no coverage data");
                continue;
            }

            context.Coverage[threshold.Key] = actual;
            if (actual < threshold.Value)
            {
                shortfalls.Add(string.Create(CultureInfo.InvariantCulture, $"{threshold.Key} {actual:F1} % < {threshold.Value:F0} %"));
            }
        }

        string summary = string.Join(", ", context.Coverage.Select(static c => string.Create(CultureInfo.InvariantCulture, $"{c.Key} {c.Value:F1} %")));
        return Task.FromResult(shortfalls.Count == 0 ? StepVerdict.Pass(summary) : StepVerdict.Fail(string.Join("; ", shortfalls)));
    }

    /// <summary>
    /// Merges cobertura reports and returns line coverage in percent by assembly, and by namespace: a class whose name
    /// has more than three parts also counts under its first three (plan revision 57, N1), such as <c>Ag1.Kernel.Goals</c>.
    /// </summary>
    public static IReadOnlyDictionary<string, double> Merge(IEnumerable<string> reports)
    {
        var lines = new Dictionary<string, Dictionary<(string File, int Line), bool>>(StringComparer.Ordinal);
        foreach (string report in reports)
        {
            foreach (XElement package in XDocument.Load(report).Descendants("package"))
            {
                string assembly = package.Attribute("name")!.Value;
                if (!lines.TryGetValue(assembly, out Dictionary<(string, int), bool>? covered))
                {
                    covered = [];
                    lines.Add(assembly, covered);
                }

                foreach (XElement type in package.Descendants("class"))
                {
                    string file = type.Attribute("filename")?.Value ?? string.Empty;
                    string[] parts = (type.Attribute("name")?.Value ?? string.Empty).Split('.');
                    Dictionary<(string, int), bool>? inNamespace = null;
                    if (parts.Length > 3)
                    {
                        string name = string.Join('.', parts.Take(3));
                        if (!lines.TryGetValue(name, out inNamespace))
                        {
                            inNamespace = [];
                            lines.Add(name, inNamespace);
                        }
                    }

                    // A class lists its lines once under <lines>; the copies under each <method> are skipped.
                    foreach (XElement line in type.Elements("lines").Elements("line"))
                    {
                        var key = (file, int.Parse(line.Attribute("number")!.Value, CultureInfo.InvariantCulture));
                        bool hit = long.Parse(line.Attribute("hits")!.Value, CultureInfo.InvariantCulture) > 0;
                        covered[key] = hit || covered.GetValueOrDefault(key);
                        inNamespace?[key] = hit || inNamespace.GetValueOrDefault(key);
                    }
                }
            }
        }

        return lines
            .Where(static assembly => assembly.Value.Count > 0)
            .ToDictionary(
                static assembly => assembly.Key,
                static assembly => 100.0 * assembly.Value.Values.Count(static hit => hit) / assembly.Value.Count,
                StringComparer.Ordinal);
    }
}
