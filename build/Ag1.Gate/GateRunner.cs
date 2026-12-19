using System.Diagnostics;
using System.Globalization;

namespace Ag1.Gate;

/// <summary>
/// Runs a phase gate (design spec §9.0): the steps in order, stopping at the first failure by default. Exit code 0 means
/// every step passed, 1 means a step failed, 2 means the phase is unknown or has no steps - there is no
/// placeholder pass.
/// </summary>
internal sealed class GateRunner
{
    public const int ExitPassed = 0;
    public const int ExitFailed = 1;
    public const int ExitUnknownPhase = 2;

    private readonly PhaseRegistry _registry;
    private readonly Func<string, bool, GateContext> _createContext;
    private readonly TextWriter _log;

    public GateRunner(PhaseRegistry registry, Func<string, bool, GateContext> createContext, TextWriter log)
    {
        _registry = registry;
        _createContext = createContext;
        _log = log;
    }

    public Task<int> RunAsync(string phase, bool release, CancellationToken cancellationToken) =>
        RunAsync(phase, release, keepGoing: false, cancellationToken);

    public async Task<int> RunAsync(string phase, bool release, bool keepGoing, CancellationToken cancellationToken)
    {
        IReadOnlyList<GateStep> steps = [.. _registry.StepsFor(phase).Where(step => release || !step.ReleaseOnly)];
        if (steps.Count == 0)
        {
            await _log.WriteLineAsync($"gate: phase '{phase}' is not registered or has no steps").ConfigureAwait(false);
            return ExitUnknownPhase;
        }

        GateContext context = _createContext(phase, release);
        ResetDirectory(context.GateDirectory);
        ResetDirectory(context.PublishDirectory);
        ResetDirectory(context.PerfDirectory);
        ResetDirectory(context.HttpCacheDirectory);
        await _log.WriteLineAsync($"gate {phase}: {steps.Count} steps").ConfigureAwait(false);

        bool passed = true;
        foreach (GateStep step in steps)
        {
            // Diagnostics may gather more evidence after a failure. Never produce a release from a failed run.
            if (!passed && step is Steps.ReleasePackageStep)
            {
                continue;
            }

            await _log.WriteLineAsync($"Starting {step.Id} {step.Title}").ConfigureAwait(false);
            StepOutcome outcome = await RunStepAsync(step, context, cancellationToken).ConfigureAwait(false);
            context.Outcomes.Add(outcome);
            await _log.WriteLineAsync(string.Create(
                CultureInfo.InvariantCulture,
                $"[{outcome.Id} {outcome.Title}] {(outcome.Passed ? "PASS" : "FAIL")} ({outcome.Duration.TotalSeconds:F1} s) {outcome.Detail}")).ConfigureAwait(false);
            if (!outcome.Passed)
            {
                passed = false;
                if (!keepGoing || step.Id is "G0" or "G1" or "G2" or "G3" or "G4")
                {
                    break;
                }
            }
        }

        context.LoadPerfMeasurements();
        await GateReport.WriteAsync(context, passed, cancellationToken).ConfigureAwait(false);
        await _log.WriteLineAsync($"gate {phase}: {(passed ? "PASS" : "FAIL")} - report at {context.Relative(Path.Combine(context.GateDirectory, GateReport.MarkdownName))}").ConfigureAwait(false);
        return passed ? ExitPassed : ExitFailed;
    }

    private static async Task<StepOutcome> RunStepAsync(GateStep step, GateContext context, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        StepVerdict verdict;
        try
        {
            verdict = await step.RunAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // A step that throws has not passed; the gate reports it instead of crashing without a report.
            verdict = StepVerdict.Fail($"{error.GetType().Name}: {error.Message}");
        }

        return new StepOutcome(step.Id, step.Title, verdict.Passed, Stopwatch.GetElapsedTime(started), verdict.Detail, context.TakeCommands());
    }

    private static void ResetDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        Directory.CreateDirectory(directory);
    }
}
