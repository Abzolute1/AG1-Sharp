using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.LiveSmoke;

/// <summary>
/// The six scenarios, each a real turn of the gate's Host driven over its pipe, each small. A turn's requests are the transcript's
/// lines recorded while its stage was set; each verdict reads only them and the turn's result.
/// </summary>
internal static class Scenarios
{
    /// <summary>The workspace file of the tool loop, and what it holds before and must hold after.</summary>
    public const string NotesFile = "notes.txt", NotesBefore = "colour = blue\nsize = small\n", NotesAfter = "colour = green";

    private static readonly string[] LoopTools = ["read", "grep", "edit"];

    /// <summary>The prompts, kept short.</summary>
    public const string PlainPrompt = "Reply with exactly the two words: smoke ok. Use no tools.",
        LoopPrompt = "This is a short test of your tools. In notes.txt: first read it with read, then find the line that contains colour with grep, then change blue to green with edit, then read the file again with read. Answer with the file's first line only.",
        SecondPrompt = "In five words or fewer: what did you change?",
        ErrorPrompt = "Say hi.",
        CancelPrompt = "Count from 1 to 300, one number per line, with no other text.";

    /// <summary>a: one plain turn; an answer arrives and its usage is recorded.</summary>
    public static async Task<ScenarioResult> PlainAsync(ScenarioContext context, CancellationToken cancellationToken)
    {
        const string Title = "one plain turn";
        (TurnResultBody result, IReadOnlyList<Exchange> sent) = await TurnAsync(context, new GateStage("a", "a"), await SessionAsync(context, cancellationToken).ConfigureAwait(false), PlainPrompt, cancellationToken).ConfigureAwait(false);
        var fails = new List<string>();
        Outcome(result, TurnOutcome.EndTurn, fails);
        Answered(sent, fails);
        if (result.FinalText.Trim().Length == 0)
        {
            fails.Add("the answer is empty");
        }

        if (sent.Count == 1 && sent[0].Usage is { Output: 0 })
        {
            fails.Add("the usage reports no output tokens");
        }

        return ScenarioResult.Of("a", Title, fails, [], [.. sent.Select(Line), "answer: " + Cut(result.FinalText)]);
    }

    /// <summary>b: a tool loop in the granted workspace: read, grep, edit, read again, in one turn of at least three requests.</summary>
    public static async Task<(ScenarioResult Result, SessionId Session, IReadOnlyList<Exchange> Sent)> LoopAsync(ScenarioContext context, CancellationToken cancellationToken)
    {
        const string Title = "a tool loop: read, grep, edit, read back";
        SessionId session = await SessionAsync(context, cancellationToken).ConfigureAwait(false);
        (TurnResultBody result, IReadOnlyList<Exchange> sent) = await TurnAsync(context, new GateStage("b", "b"), session, LoopPrompt, cancellationToken).ConfigureAwait(false);
        var fails = new List<string>();
        Outcome(result, TurnOutcome.EndTurn, fails);
        Answered(sent, fails);
        if (sent.Count < 3)
        {
            fails.Add(Invariant($"the turn made {sent.Count} requests; a tool loop makes at least three"));
        }

        string notes = await File.ReadAllTextAsync(Path.Combine(context.WorkspaceRoot, NotesFile), cancellationToken).ConfigureAwait(false);
        if (!notes.Contains(NotesAfter, StringComparison.Ordinal))
        {
            fails.Add("notes.txt does not say '" + NotesAfter + "' after the turn");
        }

        IEnumerable<string> called = sent.Count > 0 ? sent[^1].ToolCallsSent : [];
        string[] missing = [.. LoopTools.Where(tool => !called.Contains(tool, StringComparer.Ordinal))];
        List<string> evidence = [.. sent.Select(Line), "tools the history shows called: " + string.Join(", ", called), "approvals: " + string.Join("; ", context.Client.Asked), "notes.txt now: " + Cut(notes.Replace("\n", "\\n", StringComparison.Ordinal))];
        return (ScenarioResult.Of("b", Title, fails, missing.Length > 0 ? ["the model did not call " + string.Join(", ", missing) + " (the loop is the model's choice; recorded, not failed)"] : [], evidence), session, sent);
    }

    /// <summary>c: cache and reasoning continuity within the tool loop's turn.</summary>
    public static ScenarioResult Continuity(IReadOnlyList<Exchange> loop)
    {
        (List<string> fails, List<string> unseen, List<string> evidence) = ContinuityVerdict.Judge(loop);
        return ScenarioResult.Of("c", "cache and thinking continuity within the loop", fails, unseen, evidence);
    }

    /// <summary>d: a second user turn of the tool loop's session: the prefix across turns.</summary>
    public static async Task<ScenarioResult> SecondTurnAsync(ScenarioContext context, SessionId session, IReadOnlyList<Exchange> loop, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(loop);
        const string Title = "a second turn: the prefix across turns";
        (TurnResultBody result, IReadOnlyList<Exchange> sent) = await TurnAsync(context, new GateStage("d", "b"), session, SecondPrompt, cancellationToken).ConfigureAwait(false);
        var fails = new List<string>();
        Outcome(result, TurnOutcome.EndTurn, fails);
        Answered(sent, fails);
        if (loop.Count == 0 || sent.Count == 0)
        {
            return ScenarioResult.Of("d", Title, fails, ["no request of the earlier turn or of this one to compare"], [.. sent.Select(Line)]);
        }

        (List<string> broken, List<string> unseen, List<string> evidence) = ContinuityVerdict.Judge([loop[^1], .. sent]);
        return ScenarioResult.Of("d", Title, [.. fails, .. broken], unseen, [.. evidence, "answer: " + Cut(result.FinalText)]);
    }

    /// <summary>e: a request the API refuses before generating (max_tokens -1): its words and request id reach the turn's result.</summary>
    public static async Task<ScenarioResult> ProviderErrorAsync(ScenarioContext context, CancellationToken cancellationToken)
    {
        const string Title = "a provider error that costs nothing";
        (TurnResultBody result, IReadOnlyList<Exchange> sent) = await TurnAsync(context, new GateStage("e", "e", InvalidMaxTokens: true), await SessionAsync(context, cancellationToken).ConfigureAwait(false), ErrorPrompt, cancellationToken).ConfigureAwait(false);
        var fails = new List<string>();
        Outcome(result, TurnOutcome.Failed, fails);
        if (sent.Count != 1)
        {
            fails.Add(Invariant($"{sent.Count} requests; the refused request is not retried, so there is one"));
        }

        if (sent.Count > 0)
        {
            Exchange refused = sent[0];
            if (refused.Status is not (>= 400 and < 500) || refused.Usage is not null)
            {
                fails.Add(Invariant($"the API answered {refused.Status?.ToString(CultureInfo.InvariantCulture) ?? "nothing"} {(refused.Usage is null ? "without" : "with")} usage; a refusal before generating is a 4xx without usage"));
            }

            string shown = result.ErrorMessage ?? string.Empty;
            if (refused.RequestId is not { } id || !shown.Contains(id, StringComparison.Ordinal))
            {
                fails.Add("the turn's error does not name the request id " + (refused.RequestId ?? "(none came)"));
            }

            string words = (refused.ErrorMessage ?? string.Empty).Trim();
            if (words.Length == 0 || !shown.Contains(words[..Math.Min(words.Length, 40)], StringComparison.Ordinal))
            {
                fails.Add("the turn's error does not carry the provider's words");
            }
        }

        return ScenarioResult.Of("e", Title, fails, [], [.. sent.Select(Line), "turn error: " + (result.ErrorCode ?? "-") + " " + Cut(result.ErrorMessage ?? string.Empty)]);
    }

    /// <summary>f: cancellation at the first token: the HTTP stream ends early and the turn ends cancelled.</summary>
    public static async Task<ScenarioResult> CancelAsync(ScenarioContext context, CancellationToken cancellationToken)
    {
        const string Title = "cancellation mid-stream";
        SessionId session = await SessionAsync(context, cancellationToken).ConfigureAwait(false);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        (TurnResultBody result, IReadOnlyList<Exchange> sent) = await TurnAsync(context, new GateStage("f", "f", OnFirstToken: cancel.Cancel), session, CancelPrompt, cancel.Token).ConfigureAwait(false);
        var fails = new List<string>();
        var unseen = new List<string>();
        Outcome(result, TurnOutcome.Cancelled, fails);
        if (sent.Count != 1)
        {
            fails.Add(Invariant($"{sent.Count} requests; the cancelled turn makes one"));
        }
        else if (sent[0].FirstTokenMs is null)
        {
            unseen.Add("no token arrived, so the cancel never came mid-stream");
        }
        else if (sent[0].Completed)
        {
            unseen.Add("the answer ended (message_stop) before the cancel reached the stream");
        }
        else if (!sent[0].EndedEarly)
        {
            fails.Add("the HTTP stream was not closed early");
        }

        return ScenarioResult.Of("f", Title, fails, unseen, [.. sent.Select(Line), "turn outcome: " + result.Outcome]);
    }

    /// <summary>One request as a line of evidence: the fields every scenario reads.</summary>
    public static string Line(Exchange one)
    {
        ArgumentNullException.ThrowIfNull(one);
        string usage = one.Usage is { } figures
            ? Invariant($"usage input {figures.Input} / output {figures.Output} / cache_creation {figures.CacheCreation} / cache_read {figures.CacheRead}")
            : "no usage";
        string ttft = one.FirstTokenMs is { } first ? Invariant($"{first:0} ms") : "-";
        string other = one.Unrecognized.Count + one.UsageOther.Count == 0 ? string.Empty : "; also reported: " + Cut(string.Join("; ", one.UsageOther.Concat(one.Unrecognized)));
        return Invariant($"#{one.Index} {one.RequestId ?? "-"} {one.Status?.ToString(CultureInfo.InvariantCulture) ?? one.Refused ?? one.Failure ?? "-"} model {one.ResponseModel ?? "-"} stop {one.StopReason ?? "-"}; {usage}; first token {ttft}; blocks {string.Join(",", one.BlockTypes)}{other}");
    }

    /// <summary>A new session in the context's workspace.</summary>
    internal static async Task<SessionId> SessionAsync(ScenarioContext context, CancellationToken cancellationToken) =>
        (await context.Client.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(context.Workspace), cancellationToken).ConfigureAwait(false)).SessionId;

    /// <summary>One turn of the session under the stage, and the requests it sent.</summary>
    internal static Task<(TurnResultBody Result, IReadOnlyList<Exchange> Sent)> TurnAsync(ScenarioContext context, GateStage stage, SessionId session, string prompt, CancellationToken cancellationToken) =>
        StagedAsync(context, stage, () => context.Client.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(session, prompt), cancellationToken));

    /// <summary>A call that runs a turn (a prompt, or <c>goal.start</c>) under the stage, and the requests it sent.</summary>
    internal static async Task<(TurnResultBody Result, IReadOnlyList<Exchange> Sent)> StagedAsync(ScenarioContext context, GateStage stage, Func<Task<TurnResultBody>> call)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(call);
        int before = context.Transcript.Exchanges.Count;
        context.Guard.Stage = stage;
        try
        {
            TurnResultBody result = await call().ConfigureAwait(false);
            return (result, [.. context.Transcript.Exchanges.Skip(before)]);
        }
        finally
        {
            context.Guard.Stage = GateStage.Idle;
        }
    }

    internal static void Outcome(TurnResultBody result, TurnOutcome expected, List<string> fails)
    {
        if (result.Outcome != expected)
        {
            fails.Add($"the turn ended {result.Outcome}, not {expected}" + (result.ErrorCode is { } code ? $": {code} {Cut(result.ErrorMessage ?? string.Empty)}" : string.Empty));
        }
    }

    /// <summary>Every request answered 200 by the one model, with no fallback block.</summary>
    internal static void Answered(IReadOnlyList<Exchange> sent, List<string> fails)
    {
        if (sent.Count == 0)
        {
            fails.Add("no request was sent");
        }

        foreach (Exchange one in sent)
        {
            if (one.Status != 200)
            {
                fails.Add(Invariant($"request #{one.Index} was answered {one.Status?.ToString(CultureInfo.InvariantCulture) ?? one.Refused ?? one.Failure ?? "with nothing"}"));
            }
            else if (one.ResponseModel is not { } model || !model.StartsWith(GateLimits.Model, StringComparison.Ordinal) || one.BlockTypes.Contains("fallback", StringComparer.Ordinal))
            {
                fails.Add(Invariant($"request #{one.Index} was answered by {one.ResponseModel ?? "an unnamed model"}{(one.BlockTypes.Contains("fallback", StringComparer.Ordinal) ? " after a fallback" : string.Empty)}"));
            }
        }
    }

    internal static string Cut(string text) => text.Length <= 200 ? text : text[..200] + "...";

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
