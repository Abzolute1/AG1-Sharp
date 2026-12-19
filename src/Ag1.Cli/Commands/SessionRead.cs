using System.CommandLine;
using System.Globalization;
using System.Text;
using Ag1.Cli.Hosting;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s session read &lt;session&gt;</c> (the owner, 2026-12-05, row D-P8-125): a session's turns as plain text, for the owner or
/// another tool on this PC to inspect a run: each prompt, each answer's reasoning and words, and each call with its arguments and
/// how it ended. It reads through <c>conversation.read</c>, which is read-only and open to the automation role, and changes nothing.
/// With <c>--results</c> (2026-12-10) each call's result follows it, bounded, read through <c>conversation.result</c>; with
/// <c>--result &lt;call-id&gt;</c> one call's result is printed whole.
/// </summary>
internal static class SessionRead
{
    public static Command Create(CliContext context)
    {
        var session = new Argument<string>("session") { Description = "The session id, as 'ag1s session list' shows it." };
        var turns = new Option<int>("--turns") { Description = "How many of the latest turns, 1 to 20.", DefaultValueFactory = static _ => ConversationLimits.MaxTurns };
        var before = new Option<long?>("--before") { Description = "Only turns that started before this sequence number: pages back through a long session." };
        var results = new Option<bool>("--results") { Description = "Show each call's result after it: its first and last 1,500 characters, and how much was cut between them." };
        var result = new Option<string?>("--result") { Description = "Print the whole result of one call, named by its call id (the result lines of --results show it)." };
        var turn = new Option<string?>("--turn") { Description = "With --result: the turn the call was made in, when call ids repeat across turns." };
        Option<bool> json = SessionCommands.JsonOption();
        var command = new Command("read", "Print a session's turns: each prompt, the model's reasoning, its answers and its tool calls, with their results if you ask. Changes nothing.");
        command.Arguments.Add(session);
        foreach (Option option in (Option[])[turns, before, results, result, turn, json])
        {
            command.Options.Add(option);
        }

        command.SetAction((parsed, token) =>
        {
            if (parsed.GetValue(result) is { } callId)
            {
                return ResultAsync(context, parsed.GetValue(session)!, callId, parsed.GetValue(turn), parsed.GetValue(json), token);
            }

            if (parsed.GetValue(turn) is not null)
            {
                context.Terminal.WriteError("ag1s: --turn goes with --result, to name the turn of the call whose result you want.");
                return Task.FromResult(ExitCodes.Usage);
            }

            return ReadAsync(context, parsed.GetValue(session)!, parsed.GetValue(turns), parsed.GetValue(before), parsed.GetValue(results), parsed.GetValue(json), token);
        });
        return command;
    }

    private static Task<int> ReadAsync(CliContext context, string id, int turns, long? before, bool results, bool json, CancellationToken cancellationToken) => SessionCommands.WithIdAsync(context, id, async (link, session) =>
    {
        var request = new ConversationReadBody(session, Math.Clamp(turns, 1, ConversationLimits.MaxTurns), before);
        ConversationBody read = await link.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, request, cancellationToken).ConfigureAwait(false);
        if (json)
        {
            await WriteJsonAsync(context, link, session, read, results, cancellationToken).ConfigureAwait(false);
            return ExitCodes.Success;
        }

        if (await SummaryAsync(link, session, cancellationToken).ConfigureAwait(false) is { } summary)
        {
            context.Terminal.Write($"=== session {summary}\n");
        }

        if (read.More && read.Turns.Count > 0)
        {
            context.Terminal.Write($"=== earlier turns exist: ag1s session read {session} --before {read.Turns[0].Seq}\n");
        }

        foreach (ConversationTurnBody turn in read.Turns)
        {
            IReadOnlyDictionary<string, string>? shown = results ? await ResultsOfAsync(link, session, turn, cancellationToken).ConfigureAwait(false) : null;
            context.Terminal.Write(Transcript(turn, shown));
        }

        return ExitCodes.Success;
    }, cancellationToken);

    /// <summary>
    /// The session's own summary line (2026-12-10), as <c>ag1s session list</c> prints it, with its goal's state in words; null when the
    /// list does not hold it.
    /// </summary>
    internal static async Task<string?> SummaryAsync(HostLink link, SessionId session, CancellationToken cancellationToken)
    {
        SessionInfoBody? one = await FindAsync(link, session, cancellationToken).ConfigureAwait(false);
        return one is null ? null : SessionCommands.Line(one, await GoalStates.StallReasonAsync(link, one, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The session as <c>session.list</c> gives it, archived ones included; null when it is not listed.</summary>
    internal static async Task<SessionInfoBody?> FindAsync(HostLink link, SessionId session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(link);
        SessionListBody sessions = await link.CallAsync<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, new SessionListRequestBody(true), cancellationToken).ConfigureAwait(false);
        return sessions.Sessions.FirstOrDefault(one => one.SessionId == session);
    }

    /// <summary><c>--json</c>: the session, and the turns with their results when asked for, as one document.</summary>
    private static async Task WriteJsonAsync(CliContext context, HostLink link, SessionId session, ConversationBody read, bool results, CancellationToken cancellationToken)
    {
        SessionInfoBody? one = await FindAsync(link, session, cancellationToken).ConfigureAwait(false);
        Json.JsonDocuments.Session? summary = one is null ? null : Json.JsonMapping.Session(one, await GoalStates.StallReasonAsync(link, one, cancellationToken).ConfigureAwait(false));
        var turns = new List<Json.JsonDocuments.Turn>(read.Turns.Count);
        foreach (ConversationTurnBody turn in read.Turns)
        {
            Dictionary<string, Json.JsonDocuments.Result>? shown = null;
            if (results)
            {
                shown = new Dictionary<string, Json.JsonDocuments.Result>(StringComparer.Ordinal);
                foreach (ConversationAnswerBody answer in turn.Answers)
                {
                    foreach (ConversationCallBody call in (answer.Calls ?? []).Where(CallResults.HasResult))
                    {
                        (CallResultBody first, string text, bool whole) = await CallResults.ReadAsync(link, session, turn.TurnId, answer.Request, call.Id, cancellationToken).ConfigureAwait(false);
                        shown[ResultKey(answer.Request, call.Id)] = Json.JsonMapping.Result(first.Length, text, whole);
                    }
                }
            }

            turns.Add(Json.JsonMapping.Turn(turn, shown));
        }

        long? earlier = read.More && read.Turns.Count > 0 ? read.Turns[0].Seq : null;
        Json.CliJson.Write(context.Terminal, new Json.JsonDocuments.SessionRead(Json.CliJson.Version, summary, turns, earlier), Json.CliJsonContext.Default.SessionRead);
    }

    /// <summary>Each call of the turn that has a result, keyed by <see cref="ResultKey"/>: its result line and its result as text, bounded.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> ResultsOfAsync(HostLink link, SessionId session, ConversationTurnBody turn, CancellationToken cancellationToken)
    {
        var shown = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ConversationAnswerBody answer in turn.Answers)
        {
            foreach (ConversationCallBody call in (answer.Calls ?? []).Where(CallResults.HasResult))
            {
                (CallResultBody first, string text, bool whole) = await CallResults.ReadAsync(link, session, turn.TurnId, answer.Request, call.Id, cancellationToken).ConfigureAwait(false);
                shown[ResultKey(answer.Request, call.Id)] = Shown(session, turn.TurnId, call.Id, first.Length, text, whole);
            }
        }

        return shown;
    }

    /// <summary>A result as <c>--results</c> shows it: its line, then its text, bounded.</summary>
    internal static string Shown(SessionId session, TurnId turn, string callId, int length, string text, bool whole)
    {
        string more = $"'ag1s session read {session} --result {callId} --turn {turn}'";
        return string.Create(CultureInfo.InvariantCulture, $"result of call {callId}, {length:N0} characters\n") + CallResults.Bounded(whole ? CallResults.Render(text) : text, more);
    }

    /// <summary><c>ag1s session read &lt;session&gt; --result &lt;call-id&gt; [--turn &lt;turn-id&gt;]</c>: one call's result, whole.</summary>
    private static Task<int> ResultAsync(CliContext context, string id, string callId, string? turnText, bool json, CancellationToken cancellationToken)
    {
        TurnId? turn = null;
        if (turnText is not null)
        {
            if (!TurnId.TryParse(turnText, out TurnId named))
            {
                context.Terminal.WriteError("ag1s: that is not a turn id; 'ag1s session read' shows them, each starts with trn_.");
                return Task.FromResult(ExitCodes.Usage);
            }

            turn = named;
        }

        return SessionCommands.WithIdAsync(context, id, async (link, session) =>
        {
            (CallResultBody first, string text, bool whole) = await CallResults.ReadAsync(link, session, turn, null, callId, cancellationToken).ConfigureAwait(false);
            if (json)
            {
                var document = new Json.JsonDocuments.CallResult(Json.CliJson.Version, session.ToString(), first.TurnId.ToString(), first.Request, first.CallId, first.Tool, first.Outcome, first.Detail is { Length: > 0 } detail ? detail : null, first.Length, text, whole);
                Json.CliJson.Write(context.Terminal, document, Json.CliJsonContext.Default.CallResult);
                return ExitCodes.Success;
            }

            context.Terminal.Write(Whole(first, text, whole));
            return ExitCodes.Success;
        }, cancellationToken);
    }

    /// <summary>One call's result as <c>--result</c> prints it: a line that names the call, its detail, and all of its result.</summary>
    internal static string Whole(CallResultBody first, string text, bool whole)
    {
        ArgumentNullException.ThrowIfNull(first);
        var printed = new StringBuilder();
        printed.Append(CultureInfo.InvariantCulture, $"=== result of call {Sanitizer.Clean(first.CallId)}  {Sanitizer.Clean(first.Tool)}  {first.Outcome}  turn {first.TurnId}  request {first.Request}  {first.Length:N0} characters\n");
        if (first.Detail is { Length: > 0 } detail)
        {
            Part(printed, "detail", detail);
        }

        Part(printed, whole ? "result" : string.Create(CultureInfo.InvariantCulture, $"result, its first {text.Length:N0} characters"), whole ? CallResults.Render(text) : text, always: true);
        return printed.ToString();
    }

    /// <summary>The key of a call's result in what <see cref="Transcript"/> is given.</summary>
    internal static string ResultKey(int request, string callId) => string.Create(CultureInfo.InvariantCulture, $"{request}/{callId}");

    /// <summary>
    /// One turn as <c>ag1s session read</c> prints it, with the results in <paramref name="results"/> after their calls; every text of the
    /// user, the model or a tool is cleaned for the terminal. A turn that ended says how long it took, an answer how long its request
    /// took, and a call that ran how long it ran (2026-12-10).
    /// </summary>
    internal static string Transcript(ConversationTurnBody turn, IReadOnlyDictionary<string, string>? results)
    {
        ArgumentNullException.ThrowIfNull(turn);
        CultureInfo culture = CultureInfo.InvariantCulture;
        var text = new StringBuilder();
        text.Append(culture, $"=== turn {turn.TurnId}  seq {turn.Seq}  {(turn.Outcome is { } outcome ? outcome.ToString() : "open")}");
        text.Append(turn.ElapsedMs is { } took ? "  " + Durations.Text(took) : string.Empty);
        text.Append(turn.GoalTurn is { } goalTurn ? string.Create(culture, $"  goal turn {goalTurn}") : string.Empty).Append('\n');
        Part(text, "user" + (turn.PromptTruncated ? " (cut)" : string.Empty), SkillShown.Prompt(turn.Prompt));
        foreach (ConversationAnswerBody answer in turn.Answers)
        {
            Part(text, culture, $"reasoning, request {answer.Request}{(answer.ThinkingTruncated ? " (cut)" : string.Empty)}", answer.Thinking);

            // Every answer has its line, one with no words too, so that the calls below it are never read as an earlier answer's.
            Part(text, culture, $"assistant, request {answer.Request}, {answer.InputTokens} tokens in, {answer.OutputTokens} out, {Durations.Text(answer.ElapsedMs)}{(answer.TextTruncated ? " (cut)" : string.Empty)}", answer.Text, always: true);
            foreach (ConversationCallBody call in answer.Calls ?? [])
            {
                string ran = call.ElapsedMs is { } callTook ? " after " + Durations.Text(callTook) : string.Empty;
                string body = call.Arguments
                    + (call.Detail is { Length: > 0 } detail ? "\n" + detail : string.Empty)
                    + (call.ErrorCode is { Length: > 0 } code && call.Detail?.Contains(code, StringComparison.Ordinal) != true ? "\nerror code " + code : string.Empty)
                    + (call.FullRights == true ? "\n" + FullRightsNote : string.Empty);
                Part(text, culture, $"call {call.Name}, {call.Outcome}{ran}: {call.Summary}", body);
                if (results is not null && results.TryGetValue(ResultKey(answer.Request, call.Id), out string? result))
                {
                    int line = result.IndexOf('\n', StringComparison.Ordinal);
                    Part(text, result[..line], result[(line + 1)..], always: true);
                }
            }

            if (answer.Steering is { } update)
            {
                Part(text, culture, $"user update after request {answer.Request}", update);
            }
        }

        if (turn.Offer is { } offer)
        {
            Part(text, OfferLabel(offer), OfferBody(offer), always: true);
        }

        return text.ToString();
    }

    /// <summary>An offer as <c>ag1s session read</c> prints it under its turn: its line and its words (also after <c>ag1s session send</c>).</summary>
    internal static string OfferPart(ConversationOfferBody offer)
    {
        var text = new StringBuilder();
        Part(text, OfferLabel(offer), OfferBody(offer), always: true);
        return text.ToString();
    }

    /// <summary>The line over an offer (the decision card of 2026-12-10): whether it waits, which reply the owner pressed, or that they wrote their own.</summary>
    internal static string OfferLabel(ConversationOfferBody offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        // An offer the harness made by its own rule says so (2026-12-11); the model's offers read as before.
        string label = offer.Origin is null ? "offer" : "offer of the harness's";
        return offer.State switch
        {
            OfferStates.Chosen when offer.Chosen is { } chosen => string.Create(CultureInfo.InvariantCulture, $"{label}, reply {chosen + 1} chosen"),
            OfferStates.Replied => label + ", answered in the owner's own words",
            OfferStates.Expired => label + ", expired: its goal was not kept; start the goal again",
            _ => label + ", waiting for the owner",
        };
    }

    /// <summary>An offer's words: its explanation, its question, and its replies numbered from 1, the one chosen marked.</summary>
    internal static string OfferBody(ConversationOfferBody offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        IEnumerable<string> replies = offer.Choices.Select((choice, index) => string.Create(CultureInfo.InvariantCulture, $"  {index + 1}. {choice}{(offer.Chosen == index ? "   <- chosen" : string.Empty)}"));
        return string.Join('\n', [offer.Explanation, offer.Question, .. replies]);
    }

    /// <summary>The line under a call whose outcome is that of its run again with full rights (2026-12-10).</summary>
    internal const string FullRightsNote = "note: the sandbox blocked this command, so it was offered again with the user's full rights; the outcome, detail and result here are that run's.";

    private static void Part(StringBuilder text, IFormatProvider culture, FormattableString label, string body, bool always = false) => Part(text, label.ToString(culture), body, always);

    private static void Part(StringBuilder text, string label, string body, bool always = false)
    {
        if (body.Length == 0 && !always)
        {
            return;
        }

        string cleaned = Sanitizer.Clean(body).ReplaceLineEndings("\n").TrimEnd();
        text.Append("--- ").Append(Sanitizer.Clean(label).ReplaceLineEndings(" ")).Append('\n').Append(cleaned).Append(cleaned.Length == 0 ? string.Empty : "\n\n");
    }
}
