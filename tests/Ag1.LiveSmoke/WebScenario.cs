using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.LiveSmoke;

/// <summary>
/// m: a web fetch through the Host's own egress. The model is told to fetch <c>https://example.com/</c> with <c>web_fetch</c> (never
/// <c>web_search</c>, which the gate would deny) and quote the page's heading; the gate approves the fetch as it approves the
/// workspace's grant. A pass when the journal shows the page's egress completed, a later request carries the page inside the
/// untrusted envelope (<c>&lt;untrusted source="tool:web_fetch"</c>) with its heading, and the answer quotes the heading.
/// </summary>
internal static class WebScenario
{
    /// <summary>The prompt.</summary>
    public const string Prompt = "Fetch https://example.com/ with the web_fetch tool (do not use web_search) and tell me the page's main heading, quoted exactly.";

    /// <summary>What the gate looks for in each body.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Probes { get; } =
        [new("envelope", "<untrusted source=\"tool:web_fetch\""), new("heading", ExtendedFiles.WebHeading)];

    /// <summary>Runs m.</summary>
    public static async Task<ScenarioResult> RunAsync(ScenarioContext context, ScenarioCap cap, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(cap);
        SessionId session = await Scenarios.SessionAsync(context, cancellationToken).ConfigureAwait(false);
        context.Client.Allowed = ["web_fetch"];
        TurnResultBody result;
        IReadOnlyList<Exchange> sent;
        try
        {
            (result, sent) = await Scenarios.TurnAsync(context, new GateStage("m", "m", Cap: cap, Probes: Probes), session, Prompt, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            context.Client.Allowed = [];
        }

        JournalView view = await JournalView.ReadAsync(context.Client, cancellationToken).ConfigureAwait(false);
        return Judge(result, sent, view, JournalView.StreamOf(session), context.Client.Asked, cap.Stop);
    }

    /// <summary>The verdict of the turn.</summary>
    public static ScenarioResult Judge(TurnResultBody result, IReadOnlyList<Exchange> sent, JournalView view, string stream, IReadOnlyList<string> asked, string? capStop)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(asked);
        var fails = new List<string>();
        Scenarios.Outcome(result, TurnOutcome.EndTurn, fails);
        Scenarios.Answered(sent, fails);
        if (capStop is { } stop)
        {
            fails.Add("stopped by " + stop);
        }

        var requested = view.All("egress.requested").ToList();
        var completed = view.All("egress.completed").ToList();
        IReadOnlyList<string> called = view.ToolsCalled(stream);
        Exchange? carried = sent.FirstOrDefault(static one => one.ProbesFound.Contains("envelope", StringComparer.Ordinal) && one.ProbesFound.Contains("heading", StringComparer.Ordinal));
        var evidence = new List<string>
        {
            "tools called: " + string.Join(", ", called),
            "approvals: " + string.Join("; ", asked.Where(static one => one.Contains("web_", StringComparison.Ordinal))),
            "egress.requested: " + string.Join("; ", requested.Select(static one => JournalView.Text(one.Payload, "origin"))),
            "egress.completed: " + string.Join("; ", completed.Select(static one => JournalView.Number(one.Payload, "status") + " " + JournalView.Number(one.Payload, "responseBytes") + " bytes")),
            "the page inside the untrusted envelope: " + (carried is null ? "in no request" : "request #" + carried.Index),
            "answer: " + Scenarios.Cut(result.FinalText),
        };
        evidence.AddRange(sent.Select(Scenarios.Line));
        if (!called.Contains("web_fetch", StringComparer.Ordinal))
        {
            fails.Add("the model did not call web_fetch" + (called.Contains("web_search", StringComparer.Ordinal) ? " (it called web_search, which was denied)" : string.Empty));
        }

        if (!requested.Exists(static one => string.Equals(JournalView.Text(one.Payload, "origin"), "https://example.com", StringComparison.Ordinal)) || !completed.Exists(static one => JournalView.Number(one.Payload, "status") == 200))
        {
            fails.Add("the journal shows no completed egress to https://example.com");
        }

        if (carried is null)
        {
            fails.Add("no request carried the page's heading inside the web_fetch envelope");
        }

        if (!result.FinalText.Contains(ExtendedFiles.WebHeading, StringComparison.Ordinal))
        {
            fails.Add("the answer does not quote the heading " + ExtendedFiles.WebHeading);
        }

        return ScenarioResult.Of("m", ExtendedPlan.Title("m"), fails, [], evidence);
    }
}
