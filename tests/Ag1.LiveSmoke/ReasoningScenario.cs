using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.LiveSmoke;

/// <summary>
/// g: reasoning survives between requests. A tool loop whose answer needs thought between the reads (three rule files whose
/// constraints must be put together before one edit, with a wrong obvious answer in the file), so that adaptive thinking produces
/// blocks the next requests must replay. The verdict is <see cref="ContinuityVerdict"/>'s over the session's own requests: a later
/// request replays a thinking block, no response reports one dropped or mismatched (<c>input_transformations</c> empty, no
/// <c>anthropic-thinking-prefix-mismatch</c>), and each request reads from the cache the prefix the one before it read or wrote.
/// When the model does not think at all, not observable, with the thinking tokens each response reported.
/// </summary>
internal static class ReasoningScenario
{
    /// <summary>The prompt: one read per message, a thought after each, one edit, the value as the answer.</summary>
    public const string Prompt = "Three rule files constrain the port in config.txt. Read rules-1.txt, then rules-2.txt, then rules-3.txt, one read per message, "
        + "and after each read work out what the rules so far allow. Then change the port in config.txt with edit to the one value all three rules allow, "
        + "and answer with that value only.";

    /// <summary>Runs g in <paramref name="context"/>'s workspace.</summary>
    public static async Task<ScenarioResult> RunAsync(ScenarioContext context, ScenarioCap cap, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        SessionId session = await Scenarios.SessionAsync(context, cancellationToken).ConfigureAwait(false);
        (TurnResultBody result, IReadOnlyList<Exchange> sent) = await Scenarios.TurnAsync(context, new GateStage("g", "g", Cap: cap), session, Prompt, cancellationToken).ConfigureAwait(false);
        string config = await File.ReadAllTextAsync(Path.Combine(context.WorkspaceRoot, "config.txt"), cancellationToken).ConfigureAwait(false);
        return Judge(result, sent, config, cap.Stop);
    }

    /// <summary>The verdict of the turn's <paramref name="result"/>, its requests and the config file after it.</summary>
    public static ScenarioResult Judge(TurnResultBody result, IReadOnlyList<Exchange> sent, string config, string? capStop)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(config);
        var fails = new List<string>();
        Scenarios.Outcome(result, TurnOutcome.EndTurn, fails);
        Scenarios.Answered(sent, fails);
        if (capStop is not null)
        {
            fails.Add("stopped by " + capStop);
        }

        Exchange[] own = [.. sent.Where(static one => string.Equals(one.Role, RequestRoles.Main, StringComparison.Ordinal))];
        (List<string> broken, List<string> unseen, List<string> evidence) = ContinuityVerdict.Judge(own);
        string thinking = string.Join(", ", own.Select(static one => one.ThinkingTokens?.ToString(CultureInfo.InvariantCulture) ?? "-"));
        long thought = own.Sum(static one => one.ThinkingTokens ?? 0);
        bool right = config.Contains("port = " + ExtendedFiles.Port, StringComparison.Ordinal);
        List<string> notes =
        [
            .. evidence,
            "thinking tokens per request: " + thinking,
            "thinking blocks replayed per request: " + string.Join(", ", own.Select(static one => one.ThinkingBlocksSent.ToString(CultureInfo.InvariantCulture))),
            $"config.txt now sets the port to {(right ? ExtendedFiles.Port + " (right)" : "something else (the reasoning went wrong; recorded, not judged): " + Scenarios.Cut(config.Replace("\n", "\\n", StringComparison.Ordinal)))}",
            "answer: " + Scenarios.Cut(result.FinalText),
        ];
        if (thought == 0 && unseen.Count > 0)
        {
            unseen.Insert(0, "the model produced no thinking tokens in any request (" + thinking + "), so nothing was replayed");
        }

        return ScenarioResult.Of("g", ExtendedPlan.Title("g"), [.. fails, .. broken], unseen, notes);
    }
}
