using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.LiveSmoke;

/// <summary>
/// i: compaction with a real summary, continuing h's small-window session. A short turn gives the model a name to note; then one
/// turn reads five dense bulk files in a single message, which takes the request over the trigger of R7 (0.84 of the window) even
/// after the cheaper reductions, so the harness compacts: the real model writes <c>submit_summary</c> in a request of its own (offering that tool alone). Then the model is asked
/// for the name, which only the summary (or anything the model pinned in its own state) still carries: the user message that held
/// it is before the cut, and the pinned message is the bulk turn's. The gate reads the summary requests' bodies for the harness's
/// own rejection reasons, which the journal does not keep.
/// </summary>
internal static class CompactionScenario
{
    /// <summary>The prompts.</summary>
    public const string NotePrompt = "Note for later: the release name of this test is " + ExtendedFiles.ReleaseName + ". Reply with the single word: noted.",
        QuestionPrompt = "What is the release name of this test that I told you earlier? Answer with the name only.";

    /// <summary>The bulk turn's prompt.</summary>
    public static string BulkPrompt { get; } =
        "Read " + string.Join(", ", Enumerable.Range(1, ExtendedFiles.BulkFiles).Select(ExtendedFiles.BulkName))
        + " with the read tool, all of them in a single message (parallel calls). Do not summarise them; reply with the single word: done.";

    /// <summary>Runs i in h's session.</summary>
    public static async Task<ScenarioResult> RunAsync(ScenarioContext context, SessionId session, ScenarioCap cap, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(cap);
        var stage = new GateStage("i", StubScenario.Conversation, Cap: cap, Probes: StubScenario.Probes);
        int first = context.Transcript.Exchanges.Count;
        IReadOnlyList<JournalEventBody> before = (await JournalView.ReadAsync(context.Client, cancellationToken).ConfigureAwait(false)).Events;
        long head = before.Count > 0 ? before[^1].Seq : 0;
        var outcomes = new List<TurnResultBody>();
        foreach (string prompt in new[] { NotePrompt, BulkPrompt })
        {
            if (cap.Stop is null && context.Guard.BudgetStop is null)
            {
                outcomes.Add((await Scenarios.TurnAsync(context, stage, session, prompt, cancellationToken).ConfigureAwait(false)).Result);
            }
        }

        JournalView view = await JournalView.ReadAsync(context.Client, cancellationToken).ConfigureAwait(false);
        string stream = JournalView.StreamOf(session);
        TurnResultBody? question = null;
        if (view.Of(stream, "compaction.activated").Any(one => one.Seq > head) && cap.Stop is null && context.Guard.BudgetStop is null)
        {
            question = (await Scenarios.TurnAsync(context, stage, session, QuestionPrompt, cancellationToken).ConfigureAwait(false)).Result;
            view = await JournalView.ReadAsync(context.Client, cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<Exchange> mains = [.. context.Transcript.Exchanges.Where(static one => string.Equals(one.Conversation, StubScenario.Conversation, StringComparison.Ordinal) && string.Equals(one.Role, RequestRoles.Main, StringComparison.Ordinal))];
        return Judge(view, stream, head, outcomes, question, [.. context.Transcript.Exchanges.Skip(first)], mains, cap.Stop);
    }

    /// <summary>
    /// The verdict: a pass when a compaction activated in this scenario, the session's next request was accepted, and the answer
    /// names the release; a fail when a summary was asked for and none activated, a request after it was refused, or the answer is
    /// wrong; not observable when the harness never asked for a summary.
    /// </summary>
    public static ScenarioResult Judge(JournalView view, string stream, long head, IReadOnlyList<TurnResultBody> outcomes, TurnResultBody? question, IReadOnlyList<Exchange> sent, IReadOnlyList<Exchange> mains, string? capStop)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(outcomes);
        ArgumentNullException.ThrowIfNull(sent);
        var fails = new List<string>();
        var unseen = new List<string>();
        var evidence = new List<string>();
        foreach (TurnResultBody outcome in outcomes.Concat(question is null ? [] : [question]))
        {
            Scenarios.Outcome(outcome, TurnOutcome.EndTurn, fails);
        }

        Scenarios.Answered(sent, fails);
        if (capStop is { } stop)
        {
            fails.Add("stopped by " + stop);
        }

        Exchange[] summaries = [.. sent.Where(static one => string.Equals(one.Role, RequestRoles.Summary, StringComparison.Ordinal))];
        var activated = view.Of(stream, "compaction.activated").Where(one => one.Seq > head).ToList();
        var abandoned = view.Of(stream, "compaction.abandoned").Where(one => one.Seq > head).ToList();
        var written = view.Of(stream, "artifact.recorded").Where(one => one.Seq > head && JournalView.Text(one.Payload, "tool") is "submit_summary" or "compaction.checkpoint").ToList();
        evidence.Add(string.Create(CultureInfo.InvariantCulture, $"summary requests {summaries.Length}; compaction.activated {activated.Count}; compaction.abandoned {abandoned.Count}"));
        for (int index = 0; index < summaries.Length; index++)
        {
            evidence.Add(string.Create(CultureInfo.InvariantCulture, $"summary request {index + 1}: {Scenarios.Line(summaries[index])}"));
            if (summaries[index].SummaryRejection is { } reasons)
            {
                evidence.Add(string.Create(CultureInfo.InvariantCulture, $"summary request {index + 1} says the previous summary was rejected: {reasons}"));
            }
        }

        evidence.AddRange(written.Select(static one => string.Create(CultureInfo.InvariantCulture, $"summary stored by {JournalView.Text(one.Payload, "tool")}: {JournalView.Number(one.Payload, "bytes")} bytes ({JournalView.Text(one.Payload, "artifactId")})")));
        evidence.Add(written.Exists(static one => string.Equals(JournalView.Text(one.Payload, "tool"), "compaction.checkpoint", StringComparison.Ordinal))
            ? "the harness's fallback checkpoint was used"
            : summaries.Length == 0 ? "no summary was asked for"
            : summaries.Length == 1 ? "the model's summary was accepted the first time" : "the model's summary was accepted after a rejection");
        evidence.AddRange(activated.Select(static one => string.Create(CultureInfo.InvariantCulture, $"compaction.activated cut {JournalView.Number(one.Payload, "cutSeq")}, kept from {JournalView.Number(one.Payload, "keptFromSeq")}, pinned {JournalView.Number(one.Payload, "pinnedSeq")?.ToString(CultureInfo.InvariantCulture) ?? "-"}")));
        evidence.AddRange(abandoned.Select(static one => "compaction.abandoned: " + (JournalView.Text(one.Payload, "reason") ?? "?")));
        evidence.Add("last compile: " + StubScenario.LastCompile(view, stream));
        if (activated.Count == 0)
        {
            if (summaries.Length == 0 && abandoned.Count == 0)
            {
                unseen.Add("the harness never asked for a summary: the window was not over its target after the cheaper reductions");
            }
            else
            {
                fails.Add("a summary was asked for but no compaction activated");
            }

            return ScenarioResult.Of("i", ExtendedPlan.Title("i"), fails, unseen, evidence);
        }

        IReadOnlyList<(string Key, long Seq, Exchange? Request)> aligned = RewriteCheck.Align(view, stream, mains);
        Exchange? next = aligned.FirstOrDefault(one => one.Seq > activated[0].Seq).Request;
        evidence.Add("the request after the compaction: " + (next is null ? "not seen" : Scenarios.Line(next)));
        if (next is null || next.Status != 200)
        {
            fails.Add("the request after the compaction was not accepted");
        }

        (List<string> unpredicted, List<string> rebases) = RewriteCheck.Judge(view, stream, mains);
        fails.AddRange(unpredicted);
        evidence.AddRange(rebases);
        if (question is null)
        {
            unseen.Add("the question was not asked: the scenario or the run stopped first");
        }
        else
        {
            evidence.Add("answer: " + Scenarios.Cut(question.FinalText));
            if (!question.FinalText.Contains(ExtendedFiles.ReleaseName, StringComparison.Ordinal))
            {
                fails.Add("the answer does not name the release " + ExtendedFiles.ReleaseName + ": the summary lost it");
            }
        }

        return ScenarioResult.Of("i", ExtendedPlan.Title("i"), fails, unseen, evidence);
    }
}
