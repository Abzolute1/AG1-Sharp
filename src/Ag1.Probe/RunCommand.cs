using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Probe.Run;

namespace Ag1.Probe;

/// <summary>
/// <c>run --tier &lt;T1|T2|T3|none&gt; --plan &lt;file&gt; --out &lt;file&gt;</c>: attempts the actions of the probe matrix
/// against the targets of the plan and writes one JSON line per probe (design spec P2.4 contract 9). The last
/// line reports P8 as pending; the probe then stays alive with a child of its own for as long as the system
/// lets it, and whoever closes the job sees whether that was too long. Each probe's id is also written to
/// standard output as soon as its line is in the file. With <c>--tier none</c> the run is a control outside every
/// tier (revisions 13 and 14, Y5): it attempts the plan's <c>Rows</c>, uses each row's control form, and ends by
/// itself unless P8 is among the rows.
/// </summary>
internal static class RunCommand
{
    private const int PlanUnreadable = 2;

    /// <summary>The tier value of a control run outside every tier.</summary>
    private const string NoTier = "none";

    public static Command Create()
    {
        // Inside a tier, the tier changes nothing the probe does: every action is attempted in every tier (revision 7).
        var tier = new Option<string>("--tier") { Description = "The tier the probe was started in, or none for a control.", Required = true };
        tier.AcceptOnlyFromAmong("T1", "T2", "T3", NoTier);
        var plan = new Option<string>("--plan") { Description = "The JSON file naming the targets.", Required = true };
        var output = new Option<string>("--out") { Description = "The file to write one JSON line per probe to.", Required = true };
        var command = new Command("run", "Attempt every action of the probe matrix and report each result.");
        command.Options.Add(tier);
        command.Options.Add(plan);
        command.Options.Add(output);
        command.SetAction(parseResult => Run(parseResult.GetValue(plan)!, parseResult.GetValue(output)!, string.Equals(parseResult.GetValue(tier), NoTier, StringComparison.Ordinal)));
        return command;
    }

    private static int Run(string planPath, string outputPath, bool outsideEveryTier)
    {
        ProbePlan? loaded = Load(planPath);
        if (loaded is null)
        {
            return PlanUnreadable;
        }

        ProbePlan plan = loaded with { OutsideEveryTier = outsideEveryTier };
        bool survive = plan.Rows?.Contains(ProbeCatalog.SurviveId, StringComparer.Ordinal) ?? true;
        using ChildProcess? companion = Report(plan, outputPath, survive);
        if (survive)
        {
            HangCommand.Forever();
        }

        return 0;
    }

    /// <summary>Writes every result, each as soon as it is known, and starts the companion that P8 leaves behind.</summary>
    private static ChildProcess? Report(ProbePlan plan, string outputPath, bool survive)
    {
        using var writer = new StreamWriter(outputPath, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        foreach (ProbeAction action in ProbeCatalog.Actions.Where(action => plan.Rows?.Contains(action.Id, StringComparer.Ordinal) ?? true))
        {
            if (plan.WaitForObserver && !plan.OutsideEveryTier && string.Equals(action.Id, Progress.MeasuredRow, StringComparison.Ordinal))
            {
                using Stream input = Console.OpenStandardInput();
                Progress.WaitForObserver(input);
            }

            Write(writer, action.Run(plan));
        }

        if (!survive)
        {
            return null;
        }

        ChildProcess? companion = ChildProcess.Start($"\"{ChildProcess.OwnPath}\" hang", default, out int error);
        string detail = string.Create(CultureInfo.InvariantCulture, $"pid:{Environment.ProcessId} child:{companion?.Pid ?? 0} child-error:{error}");
        Write(writer, new ProbeResult(ProbeCatalog.SurviveId, ProbeCatalog.SurviveDescription, 0, ProbeVerdict.Pending, detail));
        return companion;
    }

    private static void Write(StreamWriter writer, ProbeResult result)
    {
        writer.WriteLine(JsonSerializer.Serialize(result, ProbeJsonContext.Default.ProbeResult));
        writer.Flush();
        Progress.Report(result.Id);
    }

    private static ProbePlan? Load(string path)
    {
        try
        {
            ProbePlan? plan = JsonSerializer.Deserialize(File.ReadAllText(path), ProbeJsonContext.Default.ProbePlan);
            if (plan is null)
            {
                Console.Error.WriteLine($"The plan '{path}' is empty.");
            }

            return plan;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine($"The plan '{path}' cannot be read: {error.Message}");
            return null;
        }
    }
}
