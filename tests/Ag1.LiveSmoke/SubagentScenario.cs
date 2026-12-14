using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.LiveSmoke;

/// <summary>
/// k: a subagent with a real model. The prompt tells the model to delegate a search of six short documents to an <c>explore</c>
/// child with <c>task</c>, then to read the child's full answer through the artifact its result names, then to answer. The child's
/// requests pass the same guard; the gate tells them apart by the tools they offer (<see cref="RequestRoles"/>) and keeps their
/// cost apart in the table.
/// </summary>
internal static class SubagentScenario
{
    /// <summary>The prompt.</summary>
    public const string Prompt = "Delegate this search to a subagent: call the task tool with profile explore and ask it which file under docs/ mentions saffron, "
        + "and the exact line that mentions it. Do not search yourself. When the subagent's result comes back, read its full answer through the artifact "
        + "its result names (artifact tool, op read), then tell me the file's path and the line.";

    /// <summary>Runs k.</summary>
    public static async Task<ScenarioResult> RunAsync(ScenarioContext context, ScenarioCap cap, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(cap);
        SessionId session = await Scenarios.SessionAsync(context, cancellationToken).ConfigureAwait(false);
        (TurnResultBody result, IReadOnlyList<Exchange> sent) = await Scenarios.TurnAsync(context, new GateStage("k", "k", Cap: cap), session, Prompt, cancellationToken).ConfigureAwait(false);
        JournalView view = await JournalView.ReadAsync(context.Client, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ConversationCallBody> calls = await TurnCalls.ReadAsync(context.Client, session, 1, cancellationToken).ConfigureAwait(false);
        return Judge(result, sent, view, JournalView.StreamOf(session), calls, cap.Stop);
    }

    /// <summary>
    /// A pass when the parent spawned an explore child that completed, the child made requests of its own and they were answered, the
    /// child's answer names the file, and the parent's answer names the file and the line's word; a fail otherwise.
    /// </summary>
    public static ScenarioResult Judge(TurnResultBody result, IReadOnlyList<Exchange> sent, JournalView view, string stream, IReadOnlyList<ConversationCallBody> calls, string? capStop)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(calls);
        var fails = new List<string>();
        Scenarios.Outcome(result, TurnOutcome.EndTurn, fails);
        Scenarios.Answered(sent, fails);
        if (capStop is { } stop)
        {
            fails.Add("stopped by " + stop);
        }

        Exchange[] child = [.. sent.Where(static one => string.Equals(one.Role, RequestRoles.Child, StringComparison.Ordinal))];
        Exchange[] parent = [.. sent.Where(static one => string.Equals(one.Role, RequestRoles.Main, StringComparison.Ordinal))];
        var spawned = view.Of(stream, "subagent.spawned").ToList();
        var completed = view.Of(stream, "subagent.completed").ToList();
        var failed = view.Of(stream, "subagent.failed").ToList();
        string childAnswer = completed.Select(static one => JournalView.Text(one.Payload, "summary") ?? string.Empty).FirstOrDefault() ?? string.Empty;
        ConversationCallBody[] reads = [.. calls.Where(static call => string.Equals(call.Name, "artifact", StringComparison.Ordinal))];
        var evidence = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture, $"subagent.spawned {spawned.Count} ({string.Join(", ", spawned.Select(static one => JournalView.Text(one.Payload, "profile")))}); subagent.completed {completed.Count}; subagent.failed {failed.Count} {string.Join("; ", failed.Select(static one => JournalView.Text(one.Payload, "reason")))}"),
            string.Create(CultureInfo.InvariantCulture, $"the child's requests: {child.Length}, cost {GateLimits.Usd(child.Sum(static one => one.CostUsd))}, weighted {child.Sum(static one => one.Charged):N0}; the parent's: {parent.Length}, cost {GateLimits.Usd(parent.Sum(static one => one.CostUsd))}, weighted {parent.Sum(static one => one.Charged):N0}"),
            "the child's answer (subagent.completed summary): " + Scenarios.Cut(childAnswer),
            "the parent's calls: " + string.Join(" | ", calls.Select(TurnCalls.Line)),
            "the parent read the child's full answer through its artifact: " + (reads.Length == 0 ? "no artifact call" : string.Join(" | ", reads.Select(TurnCalls.Line))),
            "answer: " + Scenarios.Cut(result.FinalText),
        };
        evidence.AddRange(sent.Select(static one => one.Role + " " + Scenarios.Line(one)));
        if (!spawned.Exists(static one => string.Equals(JournalView.Text(one.Payload, "profile"), "Explore", StringComparison.OrdinalIgnoreCase)))
        {
            fails.Add("the parent did not spawn an explore subagent");
        }

        if (completed.Count == 0)
        {
            fails.Add("no subagent completed");
        }

        if (child.Length == 0)
        {
            fails.Add("the gate saw no request of the child's own");
        }

        if (!childAnswer.Contains("kitchen", StringComparison.OrdinalIgnoreCase))
        {
            fails.Add("the child's answer does not name " + ExtendedFiles.SubagentFile);
        }

        if (!result.FinalText.Contains("kitchen", StringComparison.OrdinalIgnoreCase) || !result.FinalText.Contains(ExtendedFiles.SubagentWord, StringComparison.Ordinal))
        {
            fails.Add("the parent's answer does not give the file and its line, so it did not use the child's answer");
        }

        return ScenarioResult.Of("k", ExtendedPlan.Title("k"), fails, [], evidence);
    }
}
