using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.LiveSmoke;

/// <summary>
/// j: does the model use its working-state tools unprompted? A five-step task in a normal session, with no word about those tools.
/// An observation, never judged: which of <c>todo</c>, <c>task_state</c>, <c>memory</c>, <c>episode</c> and <c>artifact</c> the
/// model called and in what order (each <c>op.proposed</c>'s <c>kind</c> in the session's stream), and which harness-state sections
/// the last message of each later request showed (a <c>&lt;todo&gt;</c> section after a todo was added, and so on).
/// </summary>
internal static class StateToolsScenario
{
    /// <summary>The tools it watches for.</summary>
    public static readonly string[] Watched = ["todo", "task_state", "memory", "episode", "artifact"];

    /// <summary>The task: five steps, nothing about how to keep track of them.</summary>
    public const string Prompt = "Please do these five steps in this folder, in order: 1. Read plan.txt. 2. Create summary.txt containing the first line of plan.txt. "
        + "3. Create count.txt containing the number of lines in plan.txt. 4. In plan.txt change the word draft to final. "
        + "5. Tell me in one sentence what you changed.";

    /// <summary>Runs j.</summary>
    public static async Task<ScenarioResult> RunAsync(ScenarioContext context, ScenarioCap cap, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(cap);
        SessionId session = await Scenarios.SessionAsync(context, cancellationToken).ConfigureAwait(false);
        (TurnResultBody result, IReadOnlyList<Exchange> sent) = await Scenarios.TurnAsync(context, new GateStage("j", "j", Cap: cap), session, Prompt, cancellationToken).ConfigureAwait(false);
        JournalView view = await JournalView.ReadAsync(context.Client, cancellationToken).ConfigureAwait(false);
        return Judge(result, sent, view.ToolsCalled(JournalView.StreamOf(session)), cap.Stop);
    }

    /// <summary>The observation of the turn.</summary>
    public static ScenarioResult Judge(TurnResultBody result, IReadOnlyList<Exchange> sent, IReadOnlyList<string> called, string? capStop)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(called);
        string[] state = [.. called.Where(tool => Watched.Contains(tool, StringComparer.Ordinal))];
        var notes = new List<string>
        {
            "working-state tools called, in order: " + (state.Length == 0 ? "none" : string.Join(", ", state)),
            "every tool called, in order: " + string.Join(", ", called),
            "not called: " + string.Join(", ", Watched.Where(tool => !state.Contains(tool, StringComparer.Ordinal))),
        };
        notes.AddRange(sent.Select(static one => $"#{one.Index}: the last message shows the harness-state sections {(one.TailSections.Count == 0 ? "(none)" : string.Join(", ", one.TailSections))}"));
        notes.Add($"turn {result.Outcome}{(capStop is null ? string.Empty : "; stopped by " + capStop)}; answer: {Scenarios.Cut(result.FinalText)}");
        return new ScenarioResult("j", ExtendedPlan.Title("j"), Verdict.Observation, [state.Length == 0 ? "the model used none of the working-state tools" : "the model used " + string.Join(", ", state.Distinct(StringComparer.Ordinal))], notes);
    }
}
