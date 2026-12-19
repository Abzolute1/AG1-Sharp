using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>
/// The decision card's request (the owner, 2026-12-10): after a plain turn of the owner's ended with an answer whose last paragraph asks
/// the owner something, one small request to the same provider and model, whose only content is the end of that answer and an
/// instruction, with <see cref="ToolName"/> its only tool. A call whose question, explanation and replies keep their bounds
/// (<see cref="OfferLimits"/>) is recorded as <c>offer.made</c> before the turn ends. Nothing of it enters the session's conversation:
/// the model never sees the request or its answer again. Anything else (no call, a call out of bounds, a provider's error, the owner's
/// stop, the spend limits) records no offer and says nothing: the answer stands as it is. What the request used is recorded as any
/// request's is, under the turn's last request.
/// </summary>
internal sealed class DecisionOffer
{
    /// <summary>The one tool of the request. Never in the catalog and never offered to the session's model.</summary>
    public const string ToolName = "submit_offer";

    /// <summary>The most tokens the answer may have: room for a reasoning model's thinking before its call.</summary>
    internal const int MaxOutputTokens = 4_096;

    internal const string Instruction =
        "You read the end of an answer an assistant just gave its user, between <answer> and </answer>. Its last paragraph asks the user "
        + "to decide something. Call submit_offer once, and write nothing else. question: the question the user is asked, one line of at most "
        + "140 characters. explanation: one or two short sentences, at most 280 characters, that say what each choice leads to, in words of "
        + "your own; do not copy the answer's sentences or repeat the question. choices: 2 or 3 short replies the user could send as they are, each at most 40 characters, plain words with no "
        + "markup, in the language of the answer. When the answer recommends one, put it first. If the last paragraph does not ask the user "
        + "to decide anything, do not call submit_offer.";

    private const string Description = "The question that ends the answer, what each reply leads to, and 2 or 3 replies, the recommended one first.";

    private const string Schema = """
        {"type":"object","additionalProperties":false,"required":["question","explanation","choices"],"properties":{"question":{"type":"string","minLength":1,"maxLength":140},"explanation":{"type":"string","minLength":1,"maxLength":280},"choices":{"type":"array","minItems":2,"maxItems":3,"items":{"type":"string","minLength":1,"maxLength":40}}}}
        """;

    private static readonly ToolDefinition Tool = new(ToolName, Description, JsonDocument.Parse(Schema).RootElement.Clone());

    private readonly SessionJournal _journal;
    private readonly KernelPorts _ports;
    private readonly KernelOptions _options;
    private readonly ISessionObserver? _observer;

    public DecisionOffer(SessionJournal journal, KernelPorts ports, KernelOptions options, ISessionObserver? observer)
    {
        _journal = journal;
        _ports = ports;
        _options = options;
        _observer = observer;
    }

    /// <summary>
    /// Whether a turn that ended with <paramref name="outcome"/> is followed by the request: a plain turn of the owner's that the model ended
    /// itself, with no question of a permission left open, in a session with no goal at work, not stopped, and an answer ending in a question.
    /// </summary>
    public static bool Follows(KernelOptions options, bool continuesGoal, SessionRecord record, TurnOutcome outcome, bool blockedOnApproval, string answer, CancellationToken cancellationToken) =>
        options.OffersDecisions && !continuesGoal && outcome == TurnOutcome.EndTurn && !blockedOnApproval && record.ActiveGoal is null
        && !cancellationToken.IsCancellationRequested && QuestionEnding.Asks(answer);

    /// <summary>Asks <paramref name="offer"/> for replies when the turn's end calls for them (<see cref="Follows"/>); else does nothing.</summary>
    public static Task FollowAsync(DecisionOffer offer, bool continuesGoal, TurnOutcome outcome, bool blockedOnApproval, TurnId turn, int request, string answer, CancellationToken cancellationToken) =>
        Follows(offer._options, continuesGoal, offer._journal.Record, outcome, blockedOnApproval, answer, cancellationToken)
            ? offer.TryAsync(turn, request, answer, cancellationToken)
            : Task.CompletedTask;

    /// <summary>The request for replies to the end of <paramref name="answer"/>.</summary>
    internal ModelRequest Request(string answer) =>
        new(Instruction, [_options.Renderer.OfferInput(QuestionEnding.Tail(answer))], [Tool], Math.Min(MaxOutputTokens, _options.MaxOutputTokens), _options.OfferEffort);

    /// <summary>
    /// Asks for an offer for <paramref name="answer"/>, the text that ended turn <paramref name="turn"/> after its <paramref name="request"/>th
    /// request, and records it when it keeps its bounds. Never throws but for a fatal fault: every failure ends in no offer.
    /// </summary>
    public async Task TryAsync(TurnId turn, int request, string answer, CancellationToken cancellationToken)
    {
        // The request is bounded in time (2026-12-11): past the options' limit it is cancelled and ends as any failure does, in no offer.
        using var limit = new CancellationTokenSource(_options.OfferLimit, _ports.Time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            // The owner's spend limits hold this request back as any other.
            using var allowance = new RequestAllowance(_ports, _options, _journal.Record.SessionId);
            await allowance.EnterAsync(bounded.Token).ConfigureAwait(false);
            DateTimeOffset started = _ports.Time.GetUtcNow();
            ModelResponse response = await ReadAsync(answer, bounded.Token).ConfigureAwait(false);
            var facts = new List<EventPayload>();
            if (_options.Metered is { } metered && (response.InputTokens > 0 || response.OutputTokens > 0))
            {
                facts.Add(UsageMeter.Usage(turn, request, response, metered, started, _ports.Time) with { Source = ModelUsageSource.Decision });
            }

            if (response.Error is null && Offer(turn, response) is { } offer && !bounded.IsCancellationRequested)
            {
                facts.Add(offer with { ElapsedMs = (long)(_ports.Time.GetUtcNow() - started).TotalMilliseconds });
            }

            if (facts.Count > 0)
            {
                await _journal.AppendAsync([.. facts]).ConfigureAwait(false);
                UsageMeter.Tell(_observer, _journal.Record.SessionId, [.. facts]);
            }
        }
        catch (OperationCanceledException)
        {
            // The owner stopped the turn while the replies were asked for, or they took longer than the limit: none are offered, and the answer stands.
        }
        catch (Exception failed) when (!Unexpected.IsFatal(failed))
        {
            // A provider's error, a malformed stream, a spend limit, a journal that refused: no offer, and nothing said; the answer stands.
        }
    }

    /// <summary>An interrupted offer has no usable content but may already have reported billable usage.</summary>
    private async Task<ModelResponse> ReadAsync(string answer, CancellationToken cancellationToken)
    {
        var events = new List<ModelEvent>();
        try
        {
            await foreach (ModelEvent one in _ports.Model.StreamAsync(Request(answer), _options.Provider, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                events.Add(one);
            }

            return _options.Renderer.Answer(events);
        }
        catch (Exception failure) when (!Unexpected.IsFatal(failure))
        {
            return ResponseReader.Interrupted(events);
        }
    }

    /// <summary>
    /// The offer <paramref name="response"/>'s one call of <see cref="ToolName"/> makes, each text with its runs of white space made one
    /// space; null when there is no such call, more than one, or one out of bounds.
    /// </summary>
    internal static OfferMade? Offer(TurnId turn, ModelResponse response)
    {
        ToolCallBlock[] calls = [.. response.ToolCalls.Where(static call => string.Equals(call.Name, ToolName, StringComparison.Ordinal))];
        if (calls.Length != 1 || calls[0].Arguments is not { ValueKind: JsonValueKind.Object } arguments)
        {
            return null;
        }

        if (Text(arguments, "question") is not { } question || Text(arguments, "explanation") is not { } explanation
            || !arguments.TryGetProperty("choices", out JsonElement list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > OfferLimits.MaxChoices)
        {
            return null;
        }

        var choices = new List<string>();
        foreach (JsonElement choice in list.EnumerateArray())
        {
            if (choice.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            choices.Add(OneLine(choice.GetString()!));
        }

        var offer = new OfferMade(turn, question, explanation, choices);
        return OfferLimits.Problem(offer) is null ? offer : null;
    }

    private static string? Text(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? OneLine(value.GetString()!) : null;

    /// <summary>The text with every run of white space, line breaks included, made one space, and none at either end.</summary>
    internal static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
