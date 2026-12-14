using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for the <c>egress.*</c> events (design spec §7.3.4, §7.6 "Host-mediated egress"). A
/// request belongs to a started operation of the session and is numbered within it without a gap; exactly one
/// of <c>completed</c>, <c>denied</c> and <c>failed</c> closes it, once.
/// </summary>
internal static class EgressRules
{
    private const int LowestStatus = 100;
    private const int HighestStatus = 599;

    public static void Request(EgressRequested requested, SessionRow session, in EventContext context, JournalTables tables)
    {
        OperationRow operation = OperationRules.Load(requested.OperationId, session, tables);
        if (operation.State != OperationState.Started)
        {
            throw Reject.Precondition($"A request can be made only for an operation that has started; {operation.OperationId} is {operation.State}.");
        }

        if (requested.RequestSeq != tables.Egress.LastSeq(operation.OperationId) + 1)
        {
            throw Reject.Precondition($"The requests of operation {operation.OperationId} are numbered from 1 without a gap.");
        }

        bool hasBody = requested.BodyBytes > 0;
        if (!EgressRequestRules.IsMethod(requested.Method)
            || !string.Equals(EgressDestination.OriginOf(requested.Origin), requested.Origin, StringComparison.Ordinal)
            || requested.BodyBytes < 0
            || hasBody != requested.BodySha256.HasValue)
        {
            throw Reject.InvalidPayload("A request names one of the three methods, a well-formed origin, and the digest of its body exactly when it has one.");
        }

        tables.Egress.Insert(new EgressRow(
            operation.OperationId,
            requested.RequestSeq,
            EgressState.Requested,
            requested.Method,
            requested.Origin,
            requested.UrlSha256,
            requested.BodySha256,
            requested.BodyBytes,
            RemoteAddress: null,
            Status: null,
            ResponseSha256: null,
            ResponseBytes: null,
            Truncated: null,
            Reason: null,
            context.Seq,
            ClosedSeq: null));
    }

    public static void Complete(EgressCompleted completed, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (completed.Status is < LowestStatus or > HighestStatus || string.IsNullOrWhiteSpace(completed.RemoteAddress) || completed.ResponseBytes < 0)
        {
            throw Reject.InvalidPayload("A completed request names an HTTP status, the address it went to and the length of what came back.");
        }

        EgressRow open = Open(completed.OperationId, completed.RequestSeq, session, tables);
        Close(
            open with
            {
                State = EgressState.Completed,
                RemoteAddress = completed.RemoteAddress,
                Status = completed.Status,
                ResponseSha256 = completed.ResponseSha256,
                ResponseBytes = completed.ResponseBytes,
                Truncated = completed.Truncated,
            },
            context,
            tables);
    }

    public static void Deny(EgressDenied denied, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (!IsToken(denied.Reason) || denied.Address is { Length: 0 })
        {
            throw Reject.InvalidPayload("A denied request names the error that refused it.");
        }

        EgressRow open = Open(denied.OperationId, denied.RequestSeq, session, tables);
        Close(open with { State = EgressState.Denied, Reason = denied.Reason, RemoteAddress = denied.Address }, context, tables);
    }

    public static void Fail(EgressFailed failed, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (!IsToken(failed.ErrorCode))
        {
            throw Reject.InvalidPayload("A failed request names an error code.");
        }

        EgressRow open = Open(failed.OperationId, failed.RequestSeq, session, tables);
        Close(open with { State = EgressState.Failed, Reason = failed.ErrorCode }, context, tables);
    }

    /// <summary>The request, which must be one of an operation of this session and still open.</summary>
    private static EgressRow Open(OperationId operationId, int requestSeq, SessionRow session, JournalTables tables)
    {
        OperationRow operation = OperationRules.Load(operationId, session, tables);
        EgressRow row = tables.Egress.Find(operation.OperationId, requestSeq) ?? throw Reject.NotFound($"Request {requestSeq} of operation {operationId}");
        return row.State == EgressState.Requested
            ? row
            : throw Reject.Precondition($"Request {requestSeq} of operation {operationId} is already {row.State}; a request is closed once.");
    }

    private static void Close(EgressRow closed, in EventContext context, JournalTables tables)
    {
        if (!tables.Egress.TryClose(closed with { ClosedSeq = context.Seq }))
        {
            throw Reject.Precondition($"Request {closed.RequestSeq} of operation {closed.OperationId} could not be closed.");
        }
    }

    private static bool IsToken(string text) =>
        text.Length is > 0 and <= 64 && text.All(static c => char.IsAsciiLetterOrDigit(c) || c == '-');
}
