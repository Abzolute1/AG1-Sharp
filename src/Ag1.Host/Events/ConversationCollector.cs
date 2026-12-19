using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;

namespace Ag1.Host.Events;

/// <summary>Group a session stream into turns, including standalone images with no language-model events.</summary>
internal static class ConversationCollector
{
    private const int PageSize = 1_024;

    public static async Task<(List<TurnEvents> Turns, CallLinks Links)> ReadAsync(JournalReader reader, SessionId sessionId, long beforeSeq, CancellationToken cancellationToken)
    {
        var turns = new List<TurnEvents>();
        var links = new CallLinks();
        var byId = new Dictionary<TurnId, TurnEvents>();
        var goal = new GoalWatch();
        StreamId stream = StreamId.ForSession(sessionId);
        StreamVersion after = StreamVersion.Empty;
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await reader.ReadStreamAsync(stream, after, PageSize, cancellationToken).ConfigureAwait(false);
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
                var opened = new TurnEvents(started.TurnId, stored.Seq.Value, started.Prompt) { StartedUtc = stored.OccurredUtc, GoalTurn = started.GoalTurn, UploadedImage = started.UploadedImage };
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

    /// <summary>Whether the session has a goal that has not ended, as far as the stream has been read: started, and not completed or abandoned.</summary>
    private sealed class GoalWatch
    {
        public bool Open { get; set; }
    }
}
