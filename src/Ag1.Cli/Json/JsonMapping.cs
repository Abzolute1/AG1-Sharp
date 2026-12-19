using Ag1.Cli.Commands;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Json;

/// <summary>The Host's bodies as the <c>--json</c> documents give them (<see cref="JsonDocuments"/>).</summary>
internal static class JsonMapping
{
    /// <summary>A session as the list gives it, with its goal's state and the text's line.</summary>
    public static JsonDocuments.Session Session(SessionInfoBody one, string? stallReason)
    {
        ArgumentNullException.ThrowIfNull(one);
        JsonDocuments.GoalState? goal = one.Goal is { } phase && GoalStates.State(one, stallReason) is { } state
            ? new JsonDocuments.GoalState(phase, state, GoalStates.Words(one, stallReason) ?? state, string.Equals(phase, "stalled", StringComparison.Ordinal) && !string.Equals(state, "unknown", StringComparison.Ordinal) ? stallReason : null)
            : null;
        return new JsonDocuments.Session(
            one.SessionId.ToString(),
            one.WorkspaceId.ToString(),
            one.State,
            one.Title is { Length: > 0 } title ? title : null,
            one.Mode,
            one.Run,
            one.Busy == true,
            one.Asking == true,
            one.Pinned == true,
            one.Archived == true,
            one.Tainted,
            one.LastActivityUtc,
            goal,
            SessionCommands.Line(one, stallReason),
            one.Waiting,
            one.Waiting is null ? null : one.WaitingFor);
    }

    /// <summary>A turn, with the results in <paramref name="results"/>, keyed by <see cref="SessionRead.ResultKey"/>, after their calls.</summary>
    public static JsonDocuments.Turn Turn(ConversationTurnBody turn, IReadOnlyDictionary<string, JsonDocuments.Result>? results)
    {
        ArgumentNullException.ThrowIfNull(turn);
        return new JsonDocuments.Turn(
            turn.TurnId.ToString(),
            turn.Seq,
            turn.StartedUtc,
            turn.Outcome is { } outcome ? Timeline.Camel(outcome.ToString()) : null,
            turn.Outcome is null ? null : turn.ElapsedMs,
            turn.GoalTurn,
            turn.Prompt,
            turn.PromptTruncated,
            [.. turn.Answers.Select(answer => new JsonDocuments.Answer(
                answer.Request,
                answer.Text,
                answer.TextTruncated,
                answer.Thinking,
                answer.ThinkingTruncated,
                Timeline.Camel(answer.Stop.ToString()),
                answer.InputTokens,
                answer.OutputTokens,
                answer.ElapsedMs,
                [.. (answer.Calls ?? []).Select(call => new JsonDocuments.Call(
                    call.Id,
                    call.Name,
                    call.Summary,
                    call.Arguments,
                    call.Outcome,
                    call.Detail is { Length: > 0 } detail ? detail : null,
                    call.Level,
                    call.ErrorCode,
                    call.FullRights == true,
                    call.ElapsedMs,
                    results?.GetValueOrDefault(SessionRead.ResultKey(answer.Request, call.Id))))],
                answer.Steering))],
            turn.Offer is { } offer ? new JsonDocuments.Offer(offer.Question, offer.Explanation, offer.Choices, offer.State, string.Equals(offer.State, OfferStates.Chosen, StringComparison.Ordinal) ? offer.Chosen + 1 : null) : null);
    }

    /// <summary>A result whole when it is short, else its first and last characters, cut where the text output cuts it.</summary>
    public static JsonDocuments.Result Result(int length, string text, bool whole)
    {
        ArgumentNullException.ThrowIfNull(text);
        (string Head, string Tail)? split = CallResults.Split(text);
        if (!whole)
        {
            // Only the start was read: what is given is its head, and everything after it is cut.
            string head = split?.Head ?? text;
            return new JsonDocuments.Result(length, null, head, null, length - head.Length);
        }

        return split is { } parts
            ? new JsonDocuments.Result(length, null, parts.Head, parts.Tail, text.Length - parts.Head.Length - parts.Tail.Length)
            : new JsonDocuments.Result(length, text, null, null, null);
    }

    /// <summary>The usage as <c>usage.read</c> answers it.</summary>
    public static JsonDocuments.Usage Usage(UsageBody usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        return new JsonDocuments.Usage(
            CliJson.Version,
            usage.Since,
            usage.Until,
            Total(usage.Total),
            [.. usage.Sessions.Select(static one => new JsonDocuments.UsageSession(one.SessionId.ToString(), Total(one.Total), Total(one.Own), [.. one.Subagents.Select(static child => new JsonDocuments.UsageSubagent(child.SessionId.ToString(), Total(child.Total)))]))],
            [.. usage.Days.Select(static day => new JsonDocuments.UsageDay(day.Day, Total(day.Total)))],
            [.. usage.Models.Select(static model => new JsonDocuments.UsageModel(model.Provider, model.Model, Total(model.Total)))],
            new JsonDocuments.UsageLimits(usage.Limits.Currency, usage.Limits.Session, usage.Limits.Day, Cost(usage.Limits.SpentToday), usage.Limits.UnpricedToday));
    }

    private static JsonDocuments.UsageTotal Total(UsageTotalBody total) =>
        new(total.Requests, total.FreshInput, total.CacheRead, total.CacheWrite, total.Output, total.Reasoning, [.. total.Costs.Select(Cost)], total.Unpriced, total.Free, total.AtMost);

    private static JsonDocuments.Cost Cost(UsageCostBody cost) => new(cost.Currency, cost.Amount, cost.Picos);
}
