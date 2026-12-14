using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;

namespace Ag1.LiveSmoke;

/// <summary>
/// l: a goal that completes on evidence. The workspace is a package-free console app with one compile error and a verifier file whose
/// build is <c>dotnet build</c> and whose test runs the built app (the built-in test, <c>dotnet test</c>, finds no tests in a console
/// app). The .NET SDK is granted as a toolchain at exactly <c>%ProgramFiles%\dotnet</c>, which every container may read already, so
/// the grant records it and changes no access entry (<c>AclWorkspaceGrantStore.ApplyToolchainGrantAsync</c>); when the Host's
/// detection does not offer that path as grantable, the scenario is not run. The goal starts with <c>goal.start</c>; the gate answers
/// the verifier's activation and each <c>check</c>. A second turn nudges once when the first ends with the goal still open.
/// </summary>
internal static class GoalScenario
{
    /// <summary>The goal's objective and criteria.</summary>
    public const string Objective = "App.csproj does not build because of a compile error in Program.cs. Fix it. Then run check with kind build and check with kind test, "
        + "and call complete with a one-line summary and the receipt ids of both passing checks as its evidence.";

    /// <summary>The nudge, when the first turn ends with the goal open.</summary>
    public const string Nudge = "The goal is still open. Make sure the latest check build and check test both passed after your last change, then call complete citing both receipts.";

    private static readonly string[] Ends = ["goal.completed", "goal.review_required", "goal.stalled", "goal.abandoned"];

    private static readonly string[] Criteria = ["check build passes", "check test passes: the built app runs and exits with 0"];

    /// <summary>The toolchain the scenario grants: the .NET SDK's install under Program Files.</summary>
    public static string Toolchain => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");

    /// <summary>Runs l.</summary>
    public static async Task<ScenarioResult> RunAsync(ScenarioContext context, ScenarioCap cap, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(cap);
        var evidence = new List<string>();
        ToolchainDetectBody detected = await context.Client.CallAsync<EmptyBody, ToolchainDetectBody>(UiMethods.ToolchainDetect, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        evidence.AddRange(detected.Candidates.Select(static one => $"toolchain.detect: {one.Kind} {one.Path} ({one.Role}) granted {one.Granted}{(one.Refusal is null ? string.Empty : ", refusal: " + one.Refusal)}"));
        ToolchainCandidateBody? sdk = detected.Candidates.FirstOrDefault(static one => string.Equals(one.Kind, "dotnet", StringComparison.Ordinal) && string.Equals(Path.TrimEndingDirectorySeparator(one.Path), Toolchain, StringComparison.OrdinalIgnoreCase));
        if (sdk is null || sdk.Refusal is not null)
        {
            return new ScenarioResult("l", ExtendedPlan.Title("l"), Verdict.NotRun, [$"the Host does not offer {Toolchain} as a grantable toolchain{(sdk?.Refusal is { } why ? ": " + why : string.Empty)}; nothing was granted and no ACL was changed"], evidence);
        }

        if (!sdk.Granted)
        {
            context.Client.Allowed = [ApprovalSubjects.ToolchainGrant];
            try
            {
                ToolchainListBody granted = await context.Client.CallAsync<ToolchainPathBody, ToolchainListBody>(UiMethods.ToolchainGrant, new ToolchainPathBody(sdk.Path), cancellationToken).ConfigureAwait(false);
                ToolchainBody? entry = granted.Toolchains.FirstOrDefault(one => string.Equals(one.Path, sdk.Path, StringComparison.OrdinalIgnoreCase));
                evidence.Add($"toolchain.grant {sdk.Path}: {(entry is null ? "not listed" : "listed, access entry added: " + entry.EntryAdded)}");
                if (entry is null || entry.EntryAdded)
                {
                    return ScenarioResult.Of("l", ExtendedPlan.Title("l"), [entry is null ? "the toolchain grant is not listed" : "the grant added an access entry to " + sdk.Path + ", which it must never do"], [], evidence);
                }
            }
            finally
            {
                context.Client.Allowed = [];
            }
        }

        SessionId session = await Scenarios.SessionAsync(context, cancellationToken).ConfigureAwait(false);
        string stream = JournalView.StreamOf(session);
        var stage = new GateStage("l", "l", Cap: cap);
        context.Client.Allowed = ["check", ApprovalSubjects.VerifierActivate];
        var outcomes = new List<TurnResultBody>();
        var sent = new List<Exchange>();
        try
        {
            (TurnResultBody started, IReadOnlyList<Exchange> first) = await Scenarios.StagedAsync(context, stage, () => context.Client.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session, Objective, Criteria, GoalModes.Direct), cancellationToken)).ConfigureAwait(false);
            outcomes.Add(started);
            sent.AddRange(first);
            JournalView view = await JournalView.ReadAsync(context.Client, cancellationToken).ConfigureAwait(false);
            if (Open(view, stream) && cap.Stop is null && context.Guard.BudgetStop is null)
            {
                (TurnResultBody nudged, IReadOnlyList<Exchange> second) = await Scenarios.TurnAsync(context, stage, session, Nudge, cancellationToken).ConfigureAwait(false);
                outcomes.Add(nudged);
                sent.AddRange(second);
            }
        }
        finally
        {
            context.Client.Allowed = [];
        }

        JournalView after = await JournalView.ReadAsync(context.Client, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ConversationCallBody> calls = await TurnCalls.ReadAsync(context.Client, session, outcomes.Count, cancellationToken).ConfigureAwait(false);
        return Judge(after, stream, outcomes, sent, calls, evidence, cap.Stop);
    }

    /// <summary>A pass when the journal shows <c>goal.completed</c> citing receipts that all passed; a fail otherwise, with every refusal on the way.</summary>
    public static ScenarioResult Judge(JournalView view, string stream, IReadOnlyList<TurnResultBody> outcomes, IReadOnlyList<Exchange> sent, IReadOnlyList<ConversationCallBody> calls, IReadOnlyList<string> before, string? capStop)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(outcomes);
        ArgumentNullException.ThrowIfNull(calls);
        var fails = new List<string>();
        Scenarios.Answered(sent, fails);
        if (capStop is { } stop)
        {
            fails.Add("stopped by " + stop);
        }

        var receipts = view.Of(stream, "verify.recorded").ToDictionary(static one => JournalView.Text(one.Payload, "receiptId") ?? "?", static one => one, StringComparer.Ordinal);
        List<string> evidence =
        [
            .. before,
            .. view.Of(stream, "goal.started").Select(static one => "goal.started verifiers: " + string.Join(", ", JournalView.Array(one.Payload, "verifiers").Select(static pinned => JournalView.Text(pinned, "verifierId")))),
            .. receipts.Values.Select(static one => string.Create(CultureInfo.InvariantCulture, $"verify.recorded {JournalView.Text(one.Payload, "receiptId")}: {JournalView.Text(one.Payload, "verifierId")} {JournalView.Text(one.Payload, "status")}, exit {JournalView.Number(one.Payload, "exitCode")?.ToString(CultureInfo.InvariantCulture) ?? "-"}")),
            .. view.Of(stream, "goal.commit_rejected").Select(static one => "goal.commit_rejected: " + JournalView.Text(one.Payload, "reason")),
            .. view.Of(stream, "goal.review_required").Select(static one => "goal.review_required: " + string.Join(", ", JournalView.Array(one.Payload, "reasons").Select(static reason => reason.ToString()))),
            .. view.Of(stream, "goal.stalled").Select(static one => "goal.stalled: " + JournalView.Text(one.Payload, "reason")),
            .. calls.Where(static call => !string.Equals(call.Outcome, "done", StringComparison.Ordinal)).Select(static call => "refused or failed on the way: " + TurnCalls.Line(call)),
            "attempts at complete: " + calls.Count(static call => string.Equals(call.Name, "complete", StringComparison.Ordinal)).ToString(CultureInfo.InvariantCulture),
            "turns: " + string.Join("; ", outcomes.Select(static outcome => outcome.Outcome + " " + Scenarios.Cut(outcome.FinalText))),
        ];
        var completed = view.Of(stream, "goal.completed").ToList();
        if (completed.Count == 0)
        {
            fails.Add("the goal did not reach Completed" + (Open(view, stream) ? ": it is still open" : string.Empty));
            return ScenarioResult.Of("l", ExtendedPlan.Title("l"), fails, [], evidence);
        }

        string[] cited = [.. JournalView.Array(completed[0].Payload, "receipts").Select(static receipt => receipt.GetString() ?? "?")];
        evidence.Add("goal.completed on the receipts " + string.Join(", ", cited));
        string[] unpassed = [.. cited.Where(id => !receipts.TryGetValue(id, out var receipt) || !string.Equals(JournalView.Text(receipt.Payload, "status"), "Passed", StringComparison.Ordinal))];
        if (cited.Length == 0 || unpassed.Length > 0)
        {
            fails.Add("the goal completed on receipts that did not all pass: " + string.Join(", ", unpassed));
        }

        return ScenarioResult.Of("l", ExtendedPlan.Title("l"), fails, [], evidence);
    }

    /// <summary>Whether the session's goal started and has not ended in any way.</summary>
    private static bool Open(JournalView view, string stream) =>
        view.Of(stream, "goal.started").Any()
        && !Ends.Any(type => view.Of(stream, type).Any());
}
