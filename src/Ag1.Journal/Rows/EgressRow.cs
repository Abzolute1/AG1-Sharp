using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>One row of the <c>egress_requests</c> projection (journal schema 4): a request the Host was asked to make for a tool.</summary>
/// <param name="OperationId">The operation the tool ran for.</param>
/// <param name="RequestSeq">The number of the request within its operation, from 1.</param>
/// <param name="State">Where it stands.</param>
/// <param name="Method">The HTTP method.</param>
/// <param name="Origin">The origin of the URL.</param>
/// <param name="UrlSha256">The digest of the URL.</param>
/// <param name="BodySha256">The digest of the request body; null when there was none.</param>
/// <param name="BodyBytes">The length of the request body.</param>
/// <param name="RemoteAddress">The address connected to, of a completed request; the address that was refused, of a denied one that names it.</param>
/// <param name="Status">The HTTP status of a completed request.</param>
/// <param name="ResponseSha256">The digest of the response body of a completed request.</param>
/// <param name="ResponseBytes">Its length.</param>
/// <param name="Truncated">Whether it was cut.</param>
/// <param name="Reason">The error name of a denial; the error code of a failure.</param>
/// <param name="RequestedSeq">The sequence number of <c>egress.requested</c>.</param>
/// <param name="ClosedSeq">The sequence number of the event that closed it.</param>
public sealed record EgressRow(
    OperationId OperationId,
    int RequestSeq,
    EgressState State,
    string Method,
    string Origin,
    Sha256Digest UrlSha256,
    Sha256Digest? BodySha256,
    long BodyBytes,
    string? RemoteAddress,
    int? Status,
    Sha256Digest? ResponseSha256,
    long? ResponseBytes,
    bool? Truncated,
    string? Reason,
    Seq RequestedSeq,
    Seq? ClosedSeq);
