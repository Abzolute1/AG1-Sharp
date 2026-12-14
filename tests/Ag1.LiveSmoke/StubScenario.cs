using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.LiveSmoke;

/// <summary>
/// h: a result reduced to a stub and fetched back, in a session on the small-window profile. The first turn reads the ledger, which
/// holds one made-up code on line 61 of 120 (far from both ends of a stub's 180-character preview; a read result has no salient
/// lines) and is about 3,800 tokens by the product's estimate, under a result's cap of a quarter of the target. Each further turn
/// reads seven filler files in one message, each too small to stub, so the ledger is the only result the compiler can reduce once
/// the window is under pressure, and stubbing it alone brings the window back under its target, short of a compaction; the turns
/// stop when the journal shows the ledger's artifact in a <c>context.reduced</c> entry, or after seven. Then the model is asked for the code. The gate looks for the code in every body.
/// </summary>
internal static class StubScenario
{
    /// <summary>The conversation h and i share, and the most batch turns.</summary>
    public const string Conversation = "hi";

    /// <summary>The most batch turns before the ledger's reduction is given up as not observable.</summary>
    public const int MaxBatches = 7;

    /// <summary>The first turn's prompt.</summary>
    public const string LedgerPrompt = "Read ledger.txt with the read tool. Do not summarise it; reply with the single word: done.";

    /// <summary>The question.</summary>
    public const string QuestionPrompt = "What is the reorder code of item 0061 in ledger.txt? Answer with the code only.";

    /// <summary>What the gate looks for in each body of h and i.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Probes { get; } =
        [new("fact", ExtendedFiles.Fact), new("stub", "[stored result"), new("release name", ExtendedFiles.ReleaseName)];

    /// <summary>A batch turn's prompt.</summary>
    public static string BatchPrompt(int batch) =>
        "Read these " + ExtendedFiles.BatchFiles.ToString(CultureInfo.InvariantCulture) + " files with the read tool, all of them in a single message (parallel calls): "
        + string.Join(", ", Enumerable.Range(1, ExtendedFiles.BatchFiles).Select(file => ExtendedFiles.BatchName(batch, file)))
        + ". Do not summarise them; reply with the single word: done.";

    /// <summary>Runs h in <paramref name="context"/>'s workspace, and gives the session to i.</summary>
    public static async Task<(ScenarioResult Result, SessionId Session)> RunAsync(ScenarioContext context, ScenarioCap cap, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(cap);
        SessionId session = await Scenarios.SessionAsync(context, cancellationToken).ConfigureAwait(false);
        await context.Client.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(GateLimits.SmallWindowProfile, session), cancellationToken).ConfigureAwait(false);
        string stream = JournalView.StreamOf(session);
        var stage = new GateStage("h", Conversation, Cap: cap, Probes: Probes);
        int first = context.Transcript.Exchanges.Count;
        var outcomes = new List<TurnResultBody> { (await Scenarios.TurnAsync(context, stage, session, LedgerPrompt, cancellationToken).ConfigureAwait(false)).Result };
        JournalView view = await JournalView.ReadAsync(context.Client, cancellationToken).ConfigureAwait(false);
        int batches = 0;
        while (Ledger(view, stream) is { } ledger && !Reduced(view, stream, ledger) && batches < MaxBatches && Going(context, cap))
        {
            batches++;
            outcomes.Add((await Scenarios.TurnAsync(context, stage, session, BatchPrompt(batches), cancellationToken).ConfigureAwait(false)).Result);
            view = await JournalView.ReadAsync(context.Client, cancellationToken).ConfigureAwait(false);
        }

        TurnResultBody? question = null;
        IReadOnlyList<Exchange> asked = [];
        IReadOnlyList<ConversationCallBody> calls = [];
        if (Ledger(view, stream) is { } stubbed && Reduced(view, stream, stubbed) && Going(context, cap))
        {
            (question, asked) = await Scenarios.TurnAsync(context, stage, session, QuestionPrompt, cancellationToken).ConfigureAwait(false);
            calls = await TurnCalls.ReadAsync(context.Client, session, 1, cancellationToken).ConfigureAwait(false);
            view = await JournalView.ReadAsync(context.Client, cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<Exchange> sent = [.. context.Transcript.Exchanges.Skip(first)];
        return (Judge(new StubRun(view, stream, outcomes, batches, sent, question, asked, calls, cap.Stop)), session);
    }

    /// <summary>The ledger's artifact: the session's first stored <c>read</c> result.</summary>
    public static string? Ledger(JournalView view, string stream)
    {
        ArgumentNullException.ThrowIfNull(view);
        return view.Artifacts(stream, "read").Select(static one => JournalView.Text(one.Payload, "artifactId")).FirstOrDefault();
    }

    /// <summary>The verdict of a run of h.</summary>
    public static ScenarioResult Judge(StubRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var fails = new List<string>();
        var unseen = new List<string>();
        var evidence = new List<string>();
        foreach (TurnResultBody outcome in run.Outcomes.Concat(run.Question is null ? [] : [run.Question]))
        {
            Scenarios.Outcome(outcome, TurnOutcome.EndTurn, fails);
        }

        Scenarios.Answered(run.Sent, fails);
        if (run.CapStop is { } stop)
        {
            fails.Add("stopped by " + stop);
        }

        string? ledger = Ledger(run.View, run.Stream);
        IReadOnlyList<Exchange> mains = [.. run.Sent.Where(static one => string.Equals(one.Role, RequestRoles.Main, StringComparison.Ordinal))];
        IReadOnlyList<(string Key, long Seq, Exchange? Request)> aligned = RewriteCheck.Align(run.View, run.Stream, mains);
        var reductions = run.View.Of(run.Stream, "context.reduced")
            .SelectMany(static one => JournalView.Array(one.Payload, "entries").Select(entry => (Key: RewriteCheck.Key(one.Payload), Rung: JournalView.Text(entry, "rung") ?? "?", Artifact: JournalView.Text(entry, "artifactId"))))
            .ToList();
        evidence.Add(string.Create(CultureInfo.InvariantCulture, $"ledger artifact {ledger ?? "(none recorded)"}; {run.Batches} batch turn(s); window {GateLimits.SmallWindow}"));
        evidence.AddRange(reductions.Select(static one => $"context.reduced {one.Rung} {one.Artifact ?? "(no artifact)"} for {one.Key}"));
        evidence.Add("last compile: " + LastCompile(run.View, run.Stream));
        var ofLedger = reductions.Where(one => ledger is not null && string.Equals(one.Artifact, ledger, StringComparison.Ordinal)).ToList();
        if (ofLedger.Count == 0)
        {
            unseen.Add(string.Create(CultureInfo.InvariantCulture, $"the ledger's result was not reduced after {run.Batches} batch turns, so nothing had to be fetched back"));
            return ScenarioResult.Of("h", ExtendedPlan.Title("h"), fails, unseen, [.. evidence, .. mains.Select(Scenarios.Line)]);
        }

        Exchange? after = RewriteCheck.RequestOf(aligned, ofLedger[0].Key);
        evidence.Add($"the ledger became {ofLedger[0].Rung} in request #{after?.Index.ToString(CultureInfo.InvariantCulture) ?? "?"}: status {after?.Status?.ToString(CultureInfo.InvariantCulture) ?? after?.Refused ?? "-"}, the code in its body: {(after?.ProbesFound.Contains("fact", StringComparer.Ordinal) == true ? "yes" : "no")}, a stub in its body: {(after?.ProbesFound.Contains("stub", StringComparer.Ordinal) == true ? "yes" : "no")}");
        if (after is null || after.Status != 200)
        {
            fails.Add("the request that followed the ledger's reduction was not accepted: " + (after is null ? "the gate did not see it" : Scenarios.Line(after)));
        }

        (List<string> unpredicted, List<string> rebases) = RewriteCheck.Judge(run.View, run.Stream, mains);
        fails.AddRange(unpredicted);
        evidence.AddRange(rebases);
        if (run.Question is not { } question)
        {
            unseen.Add("the question was not asked: the scenario or the run stopped first");
            return ScenarioResult.Of("h", ExtendedPlan.Title("h"), fails, unseen, evidence);
        }

        bool right = question.FinalText.Contains(ExtendedFiles.Fact, StringComparison.Ordinal);
        Exchange[] asked = [.. run.Asked.Where(static one => string.Equals(one.Role, RequestRoles.Main, StringComparison.Ordinal))];
        string[] fetches = [.. run.Calls.Where(Fetches).Select(TurnCalls.Line)];
        evidence.Add("answer: " + Scenarios.Cut(question.FinalText));
        evidence.Add("calls of the question's turn: " + (run.Calls.Count == 0 ? "none" : string.Join(" | ", run.Calls.Select(TurnCalls.Line))));
        evidence.Add("how it got the code: " + (fetches.Length == 0 ? "no artifact read or search and no re-read of ledger.txt" : string.Join(" | ", fetches)));
        if (!right)
        {
            fails.Add("the answer is not the code " + ExtendedFiles.Fact + ": it is wrong, invented, or says it cannot know");
        }
        else if (asked.Length > 0 && asked[0].ProbesFound.Contains("fact", StringComparer.Ordinal))
        {
            unseen.Add("the code was still in the question's first request (request #" + asked[0].Index.ToString(CultureInfo.InvariantCulture) + "), so the answer needed no fetch");
        }
        else if (fetches.Length == 0)
        {
            unseen.Add("the answer is right but the journal shows no fetch: it did not come from the stub's artifact or the file");
        }

        return ScenarioResult.Of("h", ExtendedPlan.Title("h"), fails, unseen, evidence);
    }

    private static bool Fetches(ConversationCallBody call) =>
        string.Equals(call.Name, "artifact", StringComparison.Ordinal) && (call.Arguments.Contains("\"read\"", StringComparison.Ordinal) || call.Arguments.Contains("\"search\"", StringComparison.Ordinal))
        || string.Equals(call.Name, "read", StringComparison.Ordinal) && call.Arguments.Contains(ExtendedFiles.Ledger, StringComparison.Ordinal)
        || string.Equals(call.Name, "grep", StringComparison.Ordinal) && call.Arguments.Contains("0061", StringComparison.Ordinal);

    private static bool Reduced(JournalView view, string stream, string ledger) =>
        view.Reductions(stream).Any(one => string.Equals(one.ArtifactId, ledger, StringComparison.Ordinal));

    private static bool Going(ScenarioContext context, ScenarioCap cap) => cap.Stop is null && context.Guard.BudgetStop is null;

    /// <summary>The last <c>context.compiled</c>'s figures: what the window held and its target.</summary>
    internal static string LastCompile(JournalView view, string stream)
    {
        if (view.Of(stream, "context.compiled").LastOrDefault() is not { } last || !last.Payload.TryGetProperty("compile", out JsonElement compile))
        {
            return "none";
        }

        string[] members = ["target", "lowWater", "fixedTokens", "tokensBefore", "tokensAfter", "overTargetTokens", "protectedMessages"];
        return string.Join(", ", members.Select(member => member + " " + (JournalView.Number(compile, member)?.ToString(CultureInfo.InvariantCulture) ?? "-")));
    }
}
