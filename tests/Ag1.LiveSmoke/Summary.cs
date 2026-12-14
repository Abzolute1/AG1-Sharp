using System.Globalization;
using System.Text;

namespace Ag1.LiveSmoke;

/// <summary>The one-screen summary of a run: a line per scenario, the first reasons of any that did not pass, and the spend.</summary>
internal static class Summary
{
    private const int ReasonsShown = 3;

    /// <summary>The summary of a finished run.</summary>
    public static string Render(GateSettings settings, bool offline, IReadOnlyList<ScenarioResult> results, RunTotals totals, string transcript, IReadOnlyList<Exchange>? exchanges = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(totals);
        var text = new StringBuilder();
        Line(text, $"Live smoke gate {(offline ? "OFFLINE" : "LIVE")}: {settings.Model}, effort {settings.Effort}");
        foreach (ScenarioResult result in results)
        {
            Line(text, $"  {result.Id}  {Word(result.Verdict),-14} {result.Title}");
            foreach (string reason in result.Reasons.Take(ReasonsShown))
            {
                Line(text, $"       - {reason}");
            }

            if (result.Reasons.Count > ReasonsShown)
            {
                Line(text, $"       - and {result.Reasons.Count - ReasonsShown} more in the transcript");
            }
        }

        if (exchanges is { Count: > 0 })
        {
            text.Append(UsageTable.Render(exchanges));
        }

        Line(text, $"  requests {totals.Requests} sent, {totals.Refused} refused; spent {totals.Spent:N0} of {totals.Budget:N0} weighted tokens; cost at list price {GateLimits.Usd(totals.CostUsd)} (ceiling {GateLimits.Usd(GateLimits.CeilingUsd(totals.Budget))})");
        if (totals.BudgetStop is { } stop)
        {
            Line(text, $"  STOPPED: {stop}");
        }

        Line(text, $"  transcript {transcript}");
        Line(text, $"  exit {totals.ExitCode}");
        return text.ToString();
    }

    private static string Word(Verdict verdict) => verdict switch
    {
        Verdict.Pass => "PASS",
        Verdict.Fail => "FAIL",
        Verdict.NotObservable => "NOT OBSERVABLE",
        Verdict.Observation => "OBSERVATION",
        _ => "NOT RUN",
    };

    private static void Line(StringBuilder text, FormattableString line) => text.Append(line.ToString(CultureInfo.InvariantCulture)).Append('\n');
}
