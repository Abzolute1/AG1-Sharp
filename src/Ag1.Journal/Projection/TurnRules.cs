using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The projection rules of a turn (journal schema 3, design spec P3.4 contracts 6 and 7). A session has at
/// most one open turn. Within a turn every model request goes through the same three steps in order: compiled,
/// requested, responded; a request cannot be recorded as sent unless exactly that request was compiled first.
/// </summary>
internal static class TurnRules
{
    private static void RequireIdle(TurnId id, SessionRow session, JournalTables tables)
    {
        SessionRules.RequireActive(session, "A turn cannot start while");
        if (tables.Turns.Find(id) is not null)
        {
            throw Reject.AlreadyExists($"Turn {id}");
        }

        if (tables.Turns.FindOpen(session.SessionId) is { } open)
        {
            throw Reject.Precondition($"Session {session.SessionId} already has the open turn {open.TurnId}.");
        }
    }

    /// <summary>An image is one complete entry. It does not open a text-model request or count towards a goal.</summary>
    public static void Image(SessionImageCreated image, SessionRow session, in EventContext context, JournalTables tables)
    {
        RequireIdle(image.TurnId, session, tables);
        if (image.Width is < 1 or > Contracts.Ipc.ImageStudio.MaxSide || image.Height is < 1 or > Contracts.Ipc.ImageStudio.MaxSide
            || (long)image.Width * image.Height > Contracts.Ipc.ImageStudio.MaxPixels)
        {
            throw Reject.InvalidPayload("The image dimensions are outside the canvas limits.");
        }

        tables.Turns.Insert(new TurnRow(
            image.TurnId, session.SessionId, TurnState.Ended, TurnOutcome.EndTurn,
            Requests: 0, PendingRequest: null, PendingDigest: null, PendingSent: false, context.Seq, context.Seq));
    }

    public static void Start(TurnStarted started, SessionRow session, in EventContext context, JournalTables tables)
    {
        RequireIdle(started.TurnId, session, tables);
        LeaseRules.RequireNoneExpired(session, context, tables);
        CompactionRules.RequireNoneReserved(session, tables);

        if (started.PromptBytes < 0)
        {
            throw Reject.InvalidPayload("A prompt cannot have a negative length.");
        }

        tables.Turns.Insert(new TurnRow(
            started.TurnId,
            session.SessionId,
            TurnState.Open,
            Outcome: null,
            Requests: 0,
            PendingRequest: null,
            PendingDigest: null,
            PendingSent: false,
            context.Seq,
            EndedSeq: null));
        RequireRecording(started.TurnId, session, context);
    }

    public static SessionRow Compile(ContextCompiled compiled, SessionRow session, in EventContext context, JournalTables tables)
    {
        TurnRow turn = LoadCompiling(compiled.TurnId, compiled.Request, session, tables);
        ContextStats stats = compiled.Stats;
        if (stats.Messages < 0 || stats.HeadBytes < 0 || stats.HistoryBytes < 0 || stats.TailBytes < 0 || stats.EstimatedTokens < 0)
        {
            throw Reject.InvalidPayload("The statistics of a compiled request cannot be negative.");
        }

        tables.Turns.Update(turn with { PendingRequest = compiled.Request, PendingDigest = compiled.RequestDigest, PendingSent = false });
        context.Batch.ContextCompiled(compiled.TurnId, compiled.Request);
        return ContextRules.Report(compiled, session);
    }

    /// <summary>The open turn <paramref name="id"/>, which must be about to compile exactly <paramref name="request"/>.</summary>
    public static TurnRow LoadCompiling(TurnId id, int request, SessionRow session, JournalTables tables)
    {
        TurnRow turn = LoadOpen(id, session, tables);
        return turn.PendingRequest is null && request == turn.Requests + 1
            ? turn
            : throw Reject.Precondition($"Turn {turn.TurnId} cannot compile request {request}: {turn.Requests} are answered and {(turn.PendingRequest is null ? "none is" : "one is")} outstanding.");
    }

    public static void Request(TurnModelRequested requested, SessionRow session, JournalTables tables)
    {
        TurnRow turn = LoadOpen(requested.TurnId, session, tables);
        if (turn.PendingRequest != requested.Request || turn.PendingDigest != requested.RequestDigest || turn.PendingSent)
        {
            throw Reject.Precondition($"Turn {turn.TurnId} can only send the request it compiled last, once.");
        }

        tables.Turns.Update(turn with { PendingSent = true });
    }

    public static void Respond(TurnModelResponded responded, SessionRow session, in EventContext context, JournalTables tables)
    {
        TurnRow turn = LoadOpen(responded.TurnId, session, tables);
        if (turn.PendingRequest != responded.Request || !turn.PendingSent)
        {
            throw Reject.Precondition($"Turn {turn.TurnId} has no sent request {responded.Request} to answer.");
        }

        if (responded.ResponseBytes < 0 || responded.InputTokens < 0 || responded.OutputTokens < 0 || responded.Stop == StopReason.None
            || responded.CachedInputTokens is < 1 || responded.CachedInputTokens > responded.InputTokens)
        {
            throw Reject.InvalidPayload("The record of a model response is malformed.");
        }

        tables.Turns.Update(turn with { Requests = responded.Request, PendingRequest = null, PendingDigest = null, PendingSent = false });
        RequireRecording(responded.TurnId, session, context);
    }

    /// <summary>
    /// A transient failure of the sent request is retried (P5.4 contract 9; plan revision 64,
    /// design notes C5): the request is the turn's own, compiled and sent, and the attempt about
    /// to be made is the second to the last. The rows do not change; the order of the attempts is the Kernel's.
    /// </summary>
    /// <remarks>
    /// A request the provider refused as longer than its context (class <see cref="ErrorClass.Capacity"/>) is not sent again as it
    /// was: the overflow is recorded as the retry of attempt 2 with no delay, and the request is open to be compiled again, once
    /// the context is compacted, under the same number (audit 2026-12-02, V5). That it happens at most once a turn is the Kernel's.
    /// </remarks>
    public static void Retry(TurnRetryScheduled retry, SessionRow session, JournalTables tables)
    {
        TurnRow turn = RequireSent(retry.TurnId, retry.Request, session, tables);
        bool overflow = retry.Class == ErrorClass.Capacity;
        if (retry.Attempt is < 2 or > RetryPolicy.MaxAttempts || retry.DelayMs < 0 || retry.Class is not (ErrorClass.Transient or ErrorClass.Capacity) || !ErrorCode.IsWellFormed(retry.Code)
            || (overflow && (retry.Attempt != 2 || retry.DelayMs != 0)))
        {
            throw Reject.InvalidPayload("The record of a retry is malformed.");
        }

        if (overflow)
        {
            tables.Turns.Update(turn with { PendingRequest = null, PendingDigest = null, PendingSent = false });
        }
    }

    /// <summary>
    /// The answer a failed attempt had begun is discarded (plan revision 64, C5): the request is the turn's own, compiled and
    /// sent, and the attempt is one that a later attempt follows.
    /// </summary>
    public static void Discard(TurnResponseDiscarded discarded, SessionRow session, JournalTables tables)
    {
        RequireSent(discarded.TurnId, discarded.Request, session, tables);
        if (discarded.Attempt is < 1 or >= RetryPolicy.MaxAttempts || discarded.ResponseBytes < 0)
        {
            throw Reject.InvalidPayload("The record of a discarded response is malformed.");
        }
    }

    /// <summary>The request must have left and must still await its answer.</summary>
    internal static TurnRow RequireSent(TurnId id, int request, SessionRow session, JournalTables tables)
    {
        TurnRow turn = LoadOpen(id, session, tables);
        return turn.PendingRequest == request && turn.PendingSent
            ? turn
            : throw Reject.Precondition($"Turn {turn.TurnId} has no outstanding sent request {request}.");
    }

    /// <summary>
    /// A prompt or an answer was produced. In a session whose conversation is recorded, the message is recorded
    /// in the same batch, so it is worded once, at the moment the journal learns of it (design spec §7.12.5,
    /// CV-8). A session that recorded nothing yet is one from before conversations were recorded, or a new one
    /// whose first request the journal refuses until its conversation is recorded.
    /// </summary>
    private static void RequireRecording(TurnId turn, SessionRow session, in EventContext context)
    {
        if (session.ContextMessages > 0)
        {
            context.Batch.MessageProduced(turn);
        }
    }

    public static void End(TurnEnded ended, SessionRow session, in EventContext context, JournalTables tables)
    {
        TurnRow turn = LoadOpen(ended.TurnId, session, tables);
        if (ended.Outcome == TurnOutcome.None)
        {
            throw Reject.InvalidPayload("A turn ends with an outcome.");
        }

        tables.Turns.Update(turn with { State = TurnState.Ended, Outcome = ended.Outcome, EndedSeq = context.Seq });
        StallRules.OnTurnEnded(ended, session, context, tables);
    }

    /// <summary>
    /// Taint only ever goes one way, so recording it is never refused for the session being suspended: an
    /// operation that was running when the session stopped may still bring outside content in.
    /// </summary>
    public static SessionRow Taint(SessionTainted tainted, SessionRow session, JournalTables tables)
    {
        if (session.State == SessionState.Closed)
        {
            throw Reject.Precondition($"Session {session.SessionId} is closed.");
        }

        if (string.IsNullOrWhiteSpace(tainted.Source))
        {
            throw Reject.InvalidPayload("A taint names the source class of the content.");
        }

        if (tainted.OperationId is { } operationId)
        {
            OperationRules.Load(operationId, session, tables);
        }

        return session with { Tainted = true };
    }

    /// <summary>The open turn <paramref name="id"/> of this session.</summary>
    public static TurnRow LoadOpenTurn(TurnId id, SessionRow session, JournalTables tables) => LoadOpen(id, session, tables);

    private static TurnRow LoadOpen(TurnId id, SessionRow session, JournalTables tables)
    {
        TurnRow turn = tables.Turns.Find(id) ?? throw Reject.NotFound($"Turn {id}");
        if (turn.SessionId != session.SessionId)
        {
            throw Reject.Precondition($"Turn {id} belongs to another session.");
        }

        return turn.State == TurnState.Open ? turn : throw Reject.Precondition($"Turn {id} has ended.");
    }
}
