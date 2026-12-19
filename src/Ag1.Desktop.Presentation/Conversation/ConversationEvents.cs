using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>Orders streamed changes with transcript updates for a single session.</summary>
internal sealed class ConversationEvents(SessionId sessionId, StreamBatch batch, TranscriptViewModel transcript, DecodeSpeed speed, Action<bool> reread)
{
    private readonly string _stream = StreamId.ForSession(sessionId).ToString();

    /// <summary>One event of the connection's subscription; called on the connection's reading thread.</summary>
    public void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        switch (envelope.Method)
        {
            case UiMethods.TurnText when IpcBody.Decode<TurnTextBody>(envelope.Body) is { } text && text.SessionId == sessionId:
                batch.Text(TypedId.Format(text.TurnId), text.Text);
                break;
            case UiMethods.TurnThinking when IpcBody.Decode<TurnTextBody>(envelope.Body) is { } thought && thought.SessionId == sessionId:
                batch.Thinking(TypedId.Format(thought.TurnId), thought.Text);
                break;
            case UiMethods.TurnRetry when IpcBody.Decode<TurnRetryBody>(envelope.Body) is { } retry && retry.SessionId == sessionId:
                // Audit P13: a minimal hook, for the transcript's rebuild to take over: the answer streamed so far is withdrawn.
                batch.Then(() =>
                {
                    speed.Restart();
                    transcript.Withdraw(TypedId.Format(retry.TurnId));
                });
                break;
            case AgentMethods.TurnUltra when IpcBody.Decode<TurnUltraBody>(envelope.Body) is { } ultra && ultra.SessionId == sessionId:
                batch.Then(() => transcript.Ultra(TypedId.Format(ultra.TurnId), ultra.Text));
                break;
            case UiMethods.TurnRate when IpcBody.Decode<TurnRateBody>(envelope.Body) is { } rate && rate.SessionId == sessionId:
                batch.Then(() => Rate(rate));
                break;
            case UiMethods.TurnActivity when IpcBody.Decode<TurnActivityBody>(envelope.Body) is { } activity && activity.SessionId == sessionId:
                batch.Then(() => Activity(activity));
                break;
            case UiMethods.ApprovalRequested when IpcBody.Decode<ApprovalRequestedBody>(envelope.Body) is { } asked && asked.SessionId == sessionId:
                batch.Then(() => transcript.Ask(TypedId.Format(asked.ApprovalId), open: true));
                break;
            case UiMethods.ApprovalClosed when IpcBody.Decode<ApprovalClosedBody>(envelope.Body) is { } closed:
                batch.Then(() => transcript.Ask(TypedId.Format(closed.ApprovalId), open: false));
                break;
            case UiMethods.TurnTool when IpcBody.Decode<TurnToolBody>(envelope.Body) is { } tool && tool.SessionId == sessionId:
                var call = new LiveToolItem(tool.Tool, tool.State, tool.Summary, ConversationItems.SourcesOf(tool.Sources), tool.Description);
                batch.Then(() =>
                {
                    if (call.IsRunning)
                    {
                        // A tool that starts ends the model's request: nothing is decoded while it runs.
                        speed.Restart();
                    }

                    // A web step that starts lets go the sites of the one before; its own arrive as the Host contacts them (2026-12-03).
                    if (call.IsRunning && Ag1.Domain.Policy.AccessLevels.IsWebTool(call.Tool))
                    {
                        transcript.Results?.Sites?.Started();
                    }

                    transcript.Tool(TypedId.Format(tool.TurnId), call);
                });
                reread(false);
                break;
            case WebMethods.Site when IpcBody.Decode<WebSiteBody>(envelope.Body) is { } site && site.SessionId == sessionId:
                batch.Then(() => transcript.Results?.Sites?.Contact(site.Host, site.State));
                break;
            case UiMethods.JournalEvent when IpcBody.Decode<JournalEventBody>(envelope.Body) is { } stored && string.Equals(stored.Stream, _stream, StringComparison.Ordinal):
                if (string.Equals(stored.Type, EventTypes.TurnStarted, StringComparison.Ordinal) || string.Equals(stored.Type, EventTypes.TurnEnded, StringComparison.Ordinal))
                {
                    reread(true);
                }
                else if (string.Equals(stored.Type, EventTypes.ContextRecorded, StringComparison.Ordinal)
                    && stored.Payload.ValueKind == System.Text.Json.JsonValueKind.Object
                    && stored.Payload.TryGetProperty("steeredAfter", out _))
                {
                    reread(false);
                }

                break;
            case UiMethods.Resync:
                // Text was dropped: what arrived of the open turn is not whole, so the journal's words are read again.
                batch.Then(() =>
                {
                    speed.Restart();
                    transcript.DropStream();
                });
                reread(true);
                break;
        }
    }

    /// <summary>The server's counters for a request: the live speed's sample, and the turn's rate (C18).</summary>
    private void Rate(TurnRateBody rate)
    {
        speed.Sample(TypedId.Format(rate.TurnId), rate.Generated, rate.GeneratedMicros);
        transcript.Rate(TypedId.Format(rate.TurnId), RateText.PerSecond(rate.Generated, rate.GeneratedMicros), rate.Generated);
        if (transcript.Open is null)
        {
            // Counters given once at the request's end can come after the turn's end was read: that request has ended.
            speed.Restart();
        }
    }

    /// <summary>What the model does that its streams do not show, for the running line (D-P8-65).</summary>
    private void Activity(TurnActivityBody activity)
    {
        if (!string.Equals(activity.State, TurnActivityStates.Drafting, StringComparison.Ordinal))
        {
            // A request sent, a prompt being read or a server away: no token is decoded now (D-P8-114).
            speed.Restart();
        }

        transcript.Activity(TypedId.Format(activity.TurnId), activity.State, activity.Tool ?? string.Empty, activity.Call ?? 0, activity.Chars ?? 0, activity.Target, activity.Processed ?? 0, activity.Total ?? 0);
    }
}
