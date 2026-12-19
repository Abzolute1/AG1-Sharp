using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>
/// The exchanges of one compiled request with the model (P5.4 contract 9; plan revision 64,
/// design notes C3). A response that fails is answered by the retry policy: the same request
/// is sent again, not compiled again, so its digest, its prefix and its one reservation stand, and it is one request of
/// the turn however often it is sent.
/// </summary>
internal sealed class ModelExchange(SessionJournal journal, KernelPorts ports, KernelOptions options, ISessionObserver? observer)
{
    private const int MaxResponseEvents = 500_000;

    /// <summary>How long a request waits in all for a model server on this PC that is not listening: a restart that loads a large model from disk fits.</summary>
    internal static readonly TimeSpan ServerWaitLimit = TimeSpan.FromMinutes(5);

    /// <summary>How often a request asks again for a model server on this PC that is not listening.</summary>
    internal static readonly TimeSpan ServerPoll = TimeSpan.FromSeconds(2);

    private readonly IRandomSource _random = ports.Random ?? new CryptoRandomSource();

    /// <summary>
    /// The request's answer and its stored response events. <paramref name="answered"/> is called when an attempt's response
    /// has arrived; a failure the policy does not retry surfaces as a <see cref="ProviderException"/> with the provider's code.
    /// </summary>
    public async Task<(BlobReference Stored, ModelResponse Response)> SendAsync(TurnId turn, int number, ModelRequest request, Action answered, RequestAllowance allowance, CancellationToken cancellationToken)
    {
        long? away = null;
        bool again = false;
        for (int attempt = 1; ; attempt++)
        {
            if (again)
            {
                await allowance.EnterAsync(cancellationToken).ConfigureAwait(false);
            }

            again = true;
            DateTimeOffset started = ports.Time.GetUtcNow();
            var events = new List<ModelEvent>();
            BlobReference stored;
            ModelResponse response;
            try
            {
                await StreamAsync(turn, request, events, cancellationToken).ConfigureAwait(false);
                answered();
                stored = await ReceiptStore.StoreAsync(ports.Blobs, ModelCodec.EncodeEvents(events)).ConfigureAwait(false);
                response = options.Renderer.Answer(events);
            }
            catch (Exception failure) when (!Unexpected.IsFatal(failure))
            {
                await CountInterruptedAsync(turn, number, ResponseReader.Interrupted(events), started).ConfigureAwait(false);
                throw;
            }

            if (response.Error is not { } error)
            {
                return (stored, response);
            }

            await CountInterruptedAsync(turn, number, response, started).ConfigureAwait(false);
            allowance.Release();
            ErrorCode code = ErrorCode.IsWellFormed(error.Code) ? new ErrorCode(error.Code, error.Class) : ErrorCodes.ProviderResponseMalformed;
            if (request.ImageToolForTurn()?.OpenAiModel is not null && options.Provider.Protocol == ProviderProtocol.OpenAiResponses)
            {
                // A broken stream cannot tell us whether an image was already billed.
                throw new ProviderException(code, Described(error));
            }

            if (ServerAway(code))
            {
                // A request that found no server, or one still loading its model, was not worked on: it is no attempt, and the wait for the
                // server is no retry (D-P8-74).
                away ??= ports.Time.GetTimestamp();
                await WaitForServerAsync(turn, ports.Time.GetElapsedTime(away.Value), cancellationToken).ConfigureAwait(false);
                attempt--;
                continue;
            }

            away = null;
            ErrorClass retried = RetriedAs(code);
            RetryDecision decision = RetryPolicy.Decide(attempt, retried, error.RetryAfterMs, _random);
            if (!decision.Retries)
            {
                throw new ProviderException(code, Described(error));
            }

            // What the attempt had begun is named and never reaches the context, which is safe because tools run only after
            // the answer's stop; then the retry, and the wait, which the turn's cancellation ends.
            EventPayload[] discarded = events.Exists(static one => one is TextDelta or ThinkingDelta or ThinkingSignature or ToolCallStart or ToolCallArgsDelta or ToolCallEnd or OpaqueContent)
                ? [new TurnResponseDiscarded(turn, number, attempt, stored.Digest, stored.Size)]
                : [];
            await journal.AppendAsync([.. discarded, new TurnRetryScheduled(turn, number, attempt + 1, decision.DelayMs, retried, code.Value)]).ConfigureAwait(false);

            // Whoever showed the attempt's text is told to withdraw it, after the last of it and before any of the next (P13).
            observer?.OnRetry(journal.Record.SessionId, turn, attempt + 1, decision.DelayMs);
            await Task.Delay(TimeSpan.FromMilliseconds(decision.DelayMs), ports.Time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>An eventual answer is a separate call. Neither a retry nor giving up erases the first charge.</summary>
    private async Task CountInterruptedAsync(TurnId turn, int number, ModelResponse response, DateTimeOffset started)
    {
        if (options.Metered is { } metered && (response.InputTokens > 0 || response.OutputTokens > 0))
        {
            ModelUsageRecorded used = UsageMeter.Usage(turn, number, response, metered, started, ports.Time) with { Source = ModelUsageSource.Interrupted };
            await journal.AppendAsync(used).ConfigureAwait(false);
            UsageMeter.Tell(observer, journal.Record.SessionId, [used]);
        }
    }

    /// <summary>
    /// Whether <paramref name="code"/> says that a model server on this PC is not ready, as while it restarts: no connection to it came about,
    /// or it answered that it is still loading its model (the second live campaign of 2026-12-04, row D-P8-74). Neither did any work on the
    /// request. A server elsewhere is retried by the policy alone.
    /// </summary>
    private bool ServerAway(ErrorCode code) =>
        options.Provider.BaseUrl.IsLoopback
        && (string.Equals(code.Value, ErrorCodes.ProviderConnectFailed.Value, StringComparison.Ordinal) || string.Equals(code.Value, ErrorCodes.ProviderLoading.Value, StringComparison.Ordinal));

    /// <summary>
    /// Waits <see cref="ServerPoll"/> before the request is sent again to a server on this PC that has not been listening for <paramref name="since"/>,
    /// with the running line saying so; the turn's cancellation ends the wait at once. After <see cref="ServerWaitLimit"/> the turn fails.
    /// </summary>
    private async Task WaitForServerAsync(TurnId turn, TimeSpan since, CancellationToken cancellationToken)
    {
        if (since >= ServerWaitLimit)
        {
            throw new ProviderException(
                ErrorCodes.ProviderConnectFailed,
                $"The model server on this PC ({options.Provider.Origin}) has not been ready for {ServerWaitLimit.TotalMinutes:0} minutes. Start it again, then send the message again.");
        }

        observer?.OnActivity(journal.Record.SessionId, turn, TurnActivity.ServerAway);
        await Task.Delay(ServerPoll, ports.Time, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The class the retry policy reads a failure as. A stream that ended before its last event (AG1-PRV-010) is the adapter's
    /// External, but nothing of a cut answer was acted on, since tools run only after the answer's stop: it is asked again as
    /// any transient failure is (the second live campaign of 2026-12-04, row D-P8-73).
    /// </summary>
    internal static ErrorClass RetriedAs(ErrorCode code) =>
        string.Equals(code.Value, ErrorCodes.ProviderStreamTruncated.Value, StringComparison.Ordinal) ? ErrorClass.Transient : code.Class;

    /// <summary>
    /// What a failed answer says to the person (audit 2026-12-02, P3): the provider's own words, which the adapter redacted and cut,
    /// and the id it gave the request, so that the failure can be looked up with the provider.
    /// </summary>
    internal static string Described(Error error)
    {
        // A stream that simply ended is not the provider's report (the live campaign of 2026-12-04): it says what happened instead.
        string said = error.Message is { Length: > 0 } words ? $"The model provider reported an error instead of an answer: {words}"
            : string.Equals(error.Code, ErrorCodes.ProviderStreamTruncated.Value, StringComparison.Ordinal) ? "The model's answer stopped before its end: the connection closed before the provider's last event. Send the message again to retry."
            : string.Equals(error.Code, ErrorCodes.ModelThinkingLooped.Value, StringComparison.Ordinal) ? "The model kept repeating the same lines while thinking, on every attempt, so the turn stopped. Send the message again, or ask for a smaller step."
            : "The model provider reported an error instead of an answer.";
        return error.RequestId is { Length: > 0 } id ? $"{said} (request {id})" : said;
    }

    /// <summary>
    /// One attempt of a request: the response's events as they arrive, the text shown as it comes. Of the server's timings
    /// one is kept, the latest, in the place of the first (plan revision 75, C18), so they never multiply the stored events.
    /// </summary>
    private async Task StreamAsync(TurnId turn, ModelRequest request, List<ModelEvent> events, CancellationToken cancellationToken)
    {
        int timed = -1;

        // The running line says the model was asked and nothing came back yet, until anything does (D-P8-65).
        observer?.OnActivity(journal.Record.SessionId, turn, TurnActivity.Waiting);
        DraftWatch? drafts = observer is null ? null : new DraftWatch(observer, journal.Record.SessionId, turn, ports.Time);
        var loop = new ThinkingLoop();
        await foreach (ModelEvent one in ports.Model.StreamAsync(request, options.Provider, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (one is ImageRendering)
            {
                // Do not persist a progress event. A completed image arrives separately.
                observer?.OnActivity(journal.Record.SessionId, turn,
                    request.ImageToolForTurn()?.Source is null ? TurnActivity.CreatingImage : TurnActivity.EditingImage);
                continue;
            }

            if (one is PromptProgress progress)
            {
                // How far the server has read the prompt is shown and never stored: the answer is the same without it (D-P8-74).
                observer?.OnActivity(journal.Record.SessionId, turn, TurnActivity.Reading(progress.Processed, progress.Total));
                continue;
            }

            if (one is Timing timing)
            {
                observer?.OnModelTiming(journal.Record.SessionId, turn, timing);
                if (timed >= 0)
                {
                    events[timed] = timing;
                    continue;
                }

                timed = events.Count;
            }

            if (events.Count == MaxResponseEvents)
            {
                throw new ProviderException(ErrorCodes.ProviderResponseMalformed, "The model's response has more events than one response may.");
            }

            events.Add(one);
            drafts?.See(one);
            if (one is TextDelta text)
            {
                observer?.OnAssistantText(journal.Record.SessionId, turn, text.Text);
            }
            else if (one is ThinkingDelta thinking)
            {
                observer?.OnAssistantThinking(journal.Record.SessionId, turn, thinking.Text);
                if (loop.See(thinking.Text))
                {
                    // Thinking that repeats itself is stopped here, not at the output limit, and asked again by the retry policy (D-P8-71).
                    events.Add(new Error(ErrorCodes.ModelThinkingLooped.Class, ErrorCodes.ModelThinkingLooped.Value));
                    break;
                }
            }
        }
    }
}
