using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;

namespace Ag1.Host.Events;

/// <summary>
/// Answers <c>conversation.read</c> (plan revision 73, row D-P6-03; design notes C13): a session's
/// turns with their words, read from the session's stream and from the blobs its events name, the same blobs the
/// Kernel reads to rebuild a turn. It writes nothing, and decides nothing about the session.
/// </summary>
internal sealed class ConversationReader
{
    private const int PageSize = 1_024;

    /// <summary>How many sessions' last answers are kept.</summary>
    private const int MostCached = 16;

    private readonly JournalReader _reader;
    private readonly IBlobStore _blobs;
    private readonly IToolCatalog _catalog;
    private readonly Images.McpPictures _mcpPictures;

    /// <summary>
    /// Each session's last answer and what it was read at (audit 2026-12-02, J3): the stream's version, the root its workspace was
    /// granted at, and the request. The stream only grows and blobs never change, so the same request at the same version has the
    /// same answer, which several views asking after one event are given without reading the stream again.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<SessionId, (StreamVersion Version, string? Root, int MaxTurns, long? BeforeSeq, ConversationBody Body)> _answers = new();

    public ConversationReader(JournalReader reader, IBlobStore blobs, IToolCatalog catalog)
    {
        _reader = reader;
        _blobs = blobs;
        _catalog = catalog;
        Plans = new PlanReader(reader, blobs);
        Reviews = new ReviewReader(reader, blobs);
        Facts = new SessionFacts(reader, blobs);
        Results = new ToolResultReader(reader, blobs, catalog);
        _mcpPictures = new Images.McpPictures(blobs, new Images.PictureKeeper(blobs));
    }

    /// <summary>Answers <c>conversation.result</c> from the same journal and blobs (2026-12-03).</summary>
    public ToolResultReader Results { get; }

    /// <summary>Answers <c>review.read</c> from the same journal and blobs (C29).</summary>
    public ReviewReader Reviews { get; }

    /// <summary>A session's title and last activity, for <c>session.list</c> (C34).</summary>
    public SessionFacts Facts { get; }

    /// <summary>Answers <c>plan.read</c> from the same journal and blobs (C26).</summary>
    public PlanReader Plans { get; }

    /// <summary>The session's last turns before <see cref="ConversationReadBody.BeforeSeq"/>, oldest first.</summary>
    /// <exception cref="MalformedValueException">The number of turns asked for is outside 1 to <see cref="ConversationLimits.MaxTurns"/>.</exception>
    /// <exception cref="Ag1Exception">The session does not exist.</exception>
    public async Task<ConversationBody> ReadAsync(ConversationReadBody read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (read.MaxTurns is < 1 or > ConversationLimits.MaxTurns)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"maxTurns is 1 to {ConversationLimits.MaxTurns}.");
        }

        if (await _reader.FindSessionAsync(read.SessionId, cancellationToken).ConfigureAwait(false) is not { } session)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {read.SessionId} does not exist.");
        }

        // The session's calls are prepared as the Kernel prepared them: with the catalog of the root its workspace was granted at (T8).
        string? root = (await _reader.FindWorkspaceGrantAsync(session.WorkspaceId, cancellationToken).ConfigureAwait(false))?.RootPath;
        IToolCatalog catalog = root is null ? _catalog : _catalog.ForWorkspace(root);
        StreamVersion version = await _reader.GetStreamVersionAsync(StreamId.ForSession(read.SessionId), cancellationToken).ConfigureAwait(false);
        if (_answers.TryGetValue(read.SessionId, out var kept) && kept.Version == version && string.Equals(kept.Root, root, StringComparison.Ordinal) && kept.MaxTurns == read.MaxTurns && kept.BeforeSeq == read.BeforeSeq)
        {
            return kept.Body;
        }

        ConversationBody answer = await ReadAtAsync(read, catalog, cancellationToken).ConfigureAwait(false);
        if (_answers.Count >= MostCached)
        {
            _answers.Clear();
        }

        _answers[read.SessionId] = (version, root, read.MaxTurns, read.BeforeSeq, answer);
        return answer;
    }

    /// <summary>
    /// Every turn of the session, oldest first, whole and unpaged, for <c>outputs.read</c> (row D-P8-118): the same bodies
    /// <c>conversation.read</c> gives, with none left out for size.
    /// </summary>
    /// <exception cref="Ag1Exception">The session does not exist.</exception>
    internal async Task<IReadOnlyList<ConversationTurnBody>> AllTurnsAsync(SessionId sessionId, CancellationToken cancellationToken)
    {
        if (await _reader.FindSessionAsync(sessionId, cancellationToken).ConfigureAwait(false) is not { } session)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {sessionId} does not exist.");
        }

        string? root = (await _reader.FindWorkspaceGrantAsync(session.WorkspaceId, cancellationToken).ConfigureAwait(false))?.RootPath;
        IToolCatalog catalog = root is null ? _catalog : _catalog.ForWorkspace(root);
        (List<TurnEvents> turns, CallLinks links) = await TurnsOfAsync(sessionId, long.MaxValue, cancellationToken).ConfigureAwait(false);
        var bodies = new List<ConversationTurnBody>(turns.Count);
        foreach (TurnEvents turn in turns)
        {
            bodies.Add(await BodyOfAsync(turn, sessionId, links, catalog, cancellationToken).ConfigureAwait(false));
        }

        return bodies;
    }

    private async Task<ConversationBody> ReadAtAsync(ConversationReadBody read, IToolCatalog catalog, CancellationToken cancellationToken)
    {
        (List<TurnEvents> turns, CallLinks links) = await TurnsOfAsync(read.SessionId, read.BeforeSeq ?? long.MaxValue, cancellationToken).ConfigureAwait(false);
        int first = Math.Max(0, turns.Count - read.MaxTurns);
        var newestFirst = new List<ConversationTurnBody>(turns.Count - first);
        for (int index = turns.Count - 1; index >= first; index--)
        {
            newestFirst.Add(await BodyOfAsync(turns[index], read.SessionId, links, catalog, cancellationToken).ConfigureAwait(false));
        }

        return Page(newestFirst, earlier: first > 0);
    }

    /// <summary>
    /// The answer for <paramref name="newestFirst"/>: each turn fitted, and turns added from the newest until the next
    /// would pass <see cref="ConversationLimits.MaxBodyBytes"/>; <c>more</c> when one was left out or
    /// <paramref name="earlier"/> ones exist.
    /// </summary>
    internal static ConversationBody Page(IReadOnlyList<ConversationTurnBody> newestFirst, bool earlier)
    {
        var kept = new List<ConversationTurnBody>(newestFirst.Count);
        long size = 0;
        bool more = earlier;
        foreach (ConversationTurnBody turn in newestFirst)
        {
            ConversationTurnBody fitted = Fit(turn);
            size += SizeOf(fitted);
            if (size > ConversationLimits.MaxBodyBytes && kept.Count > 0)
            {
                more = true;
                break;
            }

            kept.Add(fitted);
        }

        kept.Reverse();
        return new ConversationBody(kept, more);
    }

    /// <summary>
    /// A turn whose encoded size alone passes the bound keeps its prompt and its latest answers whole: the words of its
    /// earliest answers are left out, flagged as cut, until it fits.
    /// </summary>
    internal static ConversationTurnBody Fit(ConversationTurnBody turn)
    {
        var answers = turn.Answers.ToList();
        for (int index = 0; index < answers.Count && SizeOf(turn with { Answers = answers }) > ConversationLimits.MaxBodyBytes; index++)
        {
            answers[index] = answers[index] with
            {
                Text = string.Empty,
                TextTruncated = true,
                Thinking = string.Empty,
                ThinkingTruncated = answers[index].Thinking.Length > 0,
                Steering = answers[index].Steering is null ? null : "[Update omitted to fit this page]"
            };
        }

        return turn with { Answers = answers };
    }

    internal static long SizeOf(ConversationTurnBody turn) => Encoding.UTF8.GetByteCount(IpcBody.Encode(turn).GetRawText());

    private async Task<(List<TurnEvents> Turns, CallLinks Links)> TurnsOfAsync(SessionId sessionId, long beforeSeq, CancellationToken cancellationToken)
    {
        var turns = new List<TurnEvents>();
        var links = new CallLinks();
        var byId = new Dictionary<TurnId, TurnEvents>();
        var goal = new GoalWatch();
        StreamId stream = StreamId.ForSession(sessionId);
        StreamVersion after = StreamVersion.Empty;
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await _reader.ReadStreamAsync(stream, after, PageSize, cancellationToken).ConfigureAwait(false);
            foreach (JournalEvent stored in page)
            {
                after = new StreamVersion(stored.StreamSeq);
                EventPayload payload = EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span);
                links.Collect(payload, stored.OccurredUtc);
                Collect(stored, payload, beforeSeq, turns, byId, goal);
            }

            if (page.Count < PageSize)
            {
                return (turns, links);
            }
        }
    }

    private static void Collect(JournalEvent stored, EventPayload payload, long beforeSeq, List<TurnEvents> turns, Dictionary<TurnId, TurnEvents> byId, GoalWatch goal)
    {
        switch (payload)
        {
            case GoalStarted:
                goal.Open = true;
                break;
            case GoalCompleted or GoalAbandoned:
                goal.Open = false;
                break;
            case SessionImageCreated image when stored.Seq.Value < beforeSeq:
                turns.Add(new TurnEvents(image.TurnId, stored.Seq.Value, image.Prompt)
                {
                    Image = image,
                    StartedUtc = stored.OccurredUtc,
                    Ended = (TurnOutcome.EndTurn, stored.Seq.Value, stored.OccurredUtc),
                });
                break;
            case TurnStarted started when stored.Seq.Value < beforeSeq:
                var opened = new TurnEvents(started.TurnId, stored.Seq.Value, started.Prompt) { StartedUtc = stored.OccurredUtc, GoalTurn = started.GoalTurn };
                turns.Add(opened);
                byId[started.TurnId] = opened;
                break;
            case TurnModelRequested requested when byId.TryGetValue(requested.TurnId, out TurnEvents? turn):
                turn.Requested[requested.Request] = stored.OccurredUtc;
                break;
            case TurnModelResponded responded when byId.TryGetValue(responded.TurnId, out TurnEvents? turn):
                turn.Responses.Add((responded, stored.OccurredUtc));
                break;
            case ContextRecorded { SteeredAfter: { } after, Messages: [var update] } recorded when byId.TryGetValue(recorded.TurnId, out TurnEvents? turn):
                turn.Updates[after] = update.Digest;
                break;
            case TurnEnded ended when byId.TryGetValue(ended.TurnId, out TurnEvents? turn):
                turn.Ended = (ended.Outcome, stored.Seq.Value, stored.OccurredUtc);
                turn.UnderGoal = goal.Open;
                break;
            case OfferMade or OfferAnswered:
                OfferBodies.Collect(payload, id => byId.GetValueOrDefault(id)?.Offers);
                break;
            case SkillLoaded loaded when turns.Count > 0 && turns[^1].Ended is null && !turns[^1].Skills.Contains(loaded.Name, StringComparer.Ordinal):
                // A skill is loaded within the turn that is running, the last one started and not ended (skills of 2026-12-10).
                turns[^1].Skills.Add(loaded.Name);
                break;
        }
    }

    private async Task<ConversationTurnBody> BodyOfAsync(TurnEvents turn, SessionId sessionId, CallLinks links, IToolCatalog catalog, CancellationToken cancellationToken)
    {
        (string prompt, bool promptCut) = Cap(Encoding.UTF8.GetString(await ReadBlobAsync(turn.Prompt, cancellationToken).ConfigureAwait(false)));
        var answers = new List<ConversationAnswerBody>(turn.Responses.Count);
        var changes = new TurnChanges();
        if (turn.Image is { } image)
        {
            var picture = new ConversationImageBody(AnswerPictures.ModelImage + "1", image.Image, image.Width, image.Height, "image/png");
            answers.Add(new ConversationAnswerBody(1, image.Edited ? "Image edited" : "Image created", false, string.Empty, false, [], StopReason.EndTurn, 0, 0, 0, Images: [picture]));
        }

        foreach ((TurnModelResponded responded, DateTimeOffset at) in turn.Responses)
        {
            IReadOnlyList<ModelEvent> events = ModelCodec.DecodeEvents(await ReadBlobAsync(responded.Response, cancellationToken).ConfigureAwait(false));
            (string text, bool textCut) = Cap(string.Concat(events.OfType<TextDelta>().Select(static delta => delta.Text)));
            (string thinking, bool thinkingCut) = Cap(string.Concat(events.OfType<ThinkingDelta>().Select(static delta => delta.Text)));
            long elapsed = turn.Requested.TryGetValue(responded.Request, out DateTimeOffset sent) ? Math.Max(0, (long)(at - sent).TotalMilliseconds) : 0;
            answers.Add(new ConversationAnswerBody(
                responded.Request,
                text,
                textCut,
                thinking,
                thinkingCut,
                [.. events.OfType<ToolCallStart>().Select(static call => call.Name)],
                responded.Stop,
                responded.InputTokens,
                responded.OutputTokens,
                elapsed,
                await WithSourcesAsync(await links.CallsAsync(sessionId, turn.TurnId, responded.Request, turn.Ended is not null, events, catalog, _blobs, cancellationToken).ConfigureAwait(false), links, changes, cancellationToken).ConfigureAwait(false),
                events.OfType<Timing>().LastOrDefault() is { } timing ? new ConversationTimingBody(timing.PromptTokens, timing.PromptMicros, timing.Generated, timing.GeneratedMicros) : null,
                Images.PictureBodies.Of(events))
            {
                Steering = turn.Updates.TryGetValue(responded.Request, out Sha256Digest update)
                    && ModelCodec.DecodeMessage(await ReadBlobAsync(update, cancellationToken).ConfigureAwait(false)) is UserMessage message
                    ? message.Text : null,
            });
        }

        long? turnElapsed = turn.Ended is { At: { } ended } ? Math.Max(0, (long)(ended - turn.StartedUtc).TotalMilliseconds) : null;
        return changes.Onto(new ConversationTurnBody(turn.TurnId, turn.Seq, prompt, promptCut, answers, turn.Ended?.Outcome, turn.Ended?.Seq, turnElapsed) { StartedUtc = turn.StartedUtc, GoalTurn = turn.GoalTurn, UnderGoal = turn.UnderGoal ? true : null, Offer = turn.Offers.Body(), Skills = turn.Skills.Count > 0 ? turn.Skills : null });
    }

    /// <summary>
    /// The calls, each that ended with its level (plan revision 77, C22) and each web call that succeeded with the pages it
    /// drew on (plan revision 76, C21), read from its receipt, which also goes into the turn's <paramref name="changes"/> (C26). A
    /// receipt that cannot be read leaves the level the end gives, no pages and no change.
    /// </summary>
    private async Task<IReadOnlyList<ConversationCallBody>> WithSourcesAsync(IReadOnlyList<(ConversationCallBody Call, Sha256Digest? Receipt)> calls, CallLinks links, TurnChanges changes, CancellationToken cancellationToken)
    {
        var result = new List<ConversationCallBody>(calls.Count);
        foreach ((ConversationCallBody call, Sha256Digest? receipt) in calls)
        {
            ToolReceipt? read = null;
            if (receipt is { } digest)
            {
                try
                {
                    read = ToolReceiptCodec.Decode(await ReadBlobAsync(digest, cancellationToken).ConfigureAwait(false));
                }
                catch (Exception unreadable) when (unreadable is IOException or FormatException or System.Text.Json.JsonException or InvalidOperationException or Ag1.Domain.Errors.Ag1Exception)
                {
                    read = null;
                }
            }

            if (read is not null)
            {
                changes.Add(read, _catalog.Entries.FirstOrDefault(entry => string.Equals(entry.Name, read.Tool, StringComparison.Ordinal))?.MutatesWorkspace == true, await DiffOfAsync(read, cancellationToken).ConfigureAwait(false));
            }

            // An MCP call's pictures are shown with it, read from the response its artifact keeps (images out of 2026-12-05, D-P8-111).
            ConversationCallBody levelled = Levelled(call, read);
            result.Add(call.Operation is { } operation && links.McpResponse(operation) is { } response
                ? levelled with { Images = await _mcpPictures.OfAsync(response, cancellationToken).ConfigureAwait(false) }
                : levelled);
        }

        return result;
    }

    /// <summary>A call with what it amounted to (C22) and, for a web call, its pages (C21).</summary>
    internal ConversationCallBody Levelled(ConversationCallBody call, ToolReceipt? receipt)
    {
        ToolLevel? said = receipt is null ? null : _catalog.LevelOf(receipt);
        IReadOnlyList<WebPageSource> sources = receipt is null ? [] : _catalog.WebSourcesOf(receipt);
        if (call.Outcome is CallOutcomes.Done && receipt?.ShellExitCode() is { } exit && exit != 0)
        {
            string reason = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Command exited with code {exit}.");
            call = call with { Outcome = CallOutcomes.Failed, Detail = call.Detail is null ? reason : call.Detail + " · " + reason };
        }

        string? level = LevelOf(call.Outcome, receipt?.Error?.Class, said);
        return call with
        {
            Level = level,
            Detail = said is { } note && string.Equals(call.Outcome, CallOutcomes.Done, StringComparison.Ordinal)
                ? call.Detail is null ? note.Note : call.Detail + " · " + note.Note
                : receipt?.Error is { } error && string.Equals(call.Outcome, CallOutcomes.Failed, StringComparison.Ordinal) ? $"{error.Message} ({error.Code})" : call.Detail,
            Sources = sources.Count == 0 ? call.Sources : sources,
        };
    }

    /// <summary>The level of a call from how its operation ended, its failure's class and what its catalog said (C22).</summary>
    internal static string? LevelOf(string outcome, Ag1.Domain.Errors.ErrorClass? failure, ToolLevel? said) => outcome switch
    {
        CallOutcomes.Done => said?.Level ?? CallLevels.Complete,
        CallOutcomes.Failed => failure switch
        {
            Ag1.Domain.Errors.ErrorClass.External => CallLevels.Unavailable,
            Ag1.Domain.Errors.ErrorClass.Capacity or Ag1.Domain.Errors.ErrorClass.Policy => CallLevels.Attention,
            _ => CallLevels.Failed,
        },
        CallOutcomes.Denied => CallLevels.Attention,
        CallOutcomes.Cancelled or CallOutcomes.NotRun => CallLevels.Notice,
        CallOutcomes.Refused => CallLevels.Failed,
        _ => null,
    };

    /// <summary>A text cut at <see cref="ConversationLimits.MaxTextLength"/>, never between the halves of a surrogate pair.</summary>
    internal static (string Text, bool Cut) Cap(string text)
    {
        if (text.Length <= ConversationLimits.MaxTextLength)
        {
            return (text, false);
        }

        int cut = ConversationLimits.MaxTextLength;
        if (char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return (text[..cut], true);
    }

    /// <summary>
    /// The text of a receipt's diff, for its line counts (C26); null when it has none, one too long to count, or one that cannot
    /// be read, so that the change is listed without its lines.
    /// </summary>
    private async Task<string?> DiffOfAsync(ToolReceipt receipt, CancellationToken cancellationToken)
    {
        if (receipt.Target is null || receipt.FindStream(ToolStreams.Diff) is not { Bytes: <= ConversationLimits.MaxDiffBytes } diff)
        {
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(await ReadBlobAsync(diff.Sha256, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception unreadable) when (unreadable is IOException or InvalidOperationException or Ag1.Domain.Errors.Ag1Exception)
        {
            return null;
        }
    }

    private async Task<byte[]> ReadBlobAsync(Sha256Digest digest, CancellationToken cancellationToken)
    {
        Stream content = await _blobs.OpenReadAsync(digest, cancellationToken).ConfigureAwait(false);
        await using (content.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer.ToArray();
        }
    }

    /// <summary>Whether the session has a goal that has not ended, as far as the stream has been read: started, and not completed or abandoned.</summary>
    private sealed class GoalWatch
    {
        public bool Open { get; set; }
    }
}
