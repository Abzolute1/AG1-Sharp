using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

// Journal schema 4 (design spec §7.6, "Host-mediated egress"; §7.3.4): what the Host was asked to send to the
// network for a tool in tier T3, on the session's stream. A request is recorded before its name is resolved,
// and exactly one of the three other events closes it. A crash can leave a request without one; nothing is
// known about it then, and nothing is added.

/// <summary><c>egress.requested</c>: a tool asked the Host to make a request, and the Host is about to judge it.</summary>
/// <param name="OperationId">The operation the tool is running for.</param>
/// <param name="RequestSeq">The number of this request within its operation, from 1.</param>
/// <param name="Method"><c>GET</c>, <c>HEAD</c> or <c>POST</c>.</param>
/// <param name="Origin">The scheme, host and port of the URL, the port left out when it is the scheme's default.</param>
/// <param name="UrlSha256">The digest of the URL; the URL itself is a blob.</param>
/// <param name="BodyBytes">The length of the request body; 0 when there is none.</param>
/// <param name="BodySha256">The digest of the request body, which is a blob; absent when there is none.</param>
public sealed record EgressRequested(
    OperationId OperationId,
    int RequestSeq,
    string Method,
    string Origin,
    Sha256Digest UrlSha256,
    long BodyBytes,
    Sha256Digest? BodySha256 = null) : EventPayload;

/// <summary><c>egress.denied</c>: a rule refused the request; nothing was sent.</summary>
/// <param name="OperationId">The operation.</param>
/// <param name="RequestSeq">The request.</param>
/// <param name="Reason">The name of the error, such as <c>EgressPrivateAddress</c>.</param>
/// <param name="Address">The address that was the reason, when one was.</param>
public sealed record EgressDenied(OperationId OperationId, int RequestSeq, string Reason, string? Address = null) : EventPayload;

/// <summary><c>egress.completed</c>: the answer is complete and stored.</summary>
/// <param name="OperationId">The operation.</param>
/// <param name="RequestSeq">The request.</param>
/// <param name="Status">The HTTP status.</param>
/// <param name="RemoteAddress">The address the Host connected to, which is the one it had checked.</param>
/// <param name="ResponseSha256">The digest of the response body as it was handed over; the body is a blob.</param>
/// <param name="ResponseBytes">Its length.</param>
/// <param name="Truncated">Whether the body was cut at the most the tool would take.</param>
public sealed record EgressCompleted(
    OperationId OperationId,
    int RequestSeq,
    int Status,
    string RemoteAddress,
    Sha256Digest ResponseSha256,
    long ResponseBytes,
    bool Truncated) : EventPayload;

/// <summary><c>egress.failed</c>: the connection or the transfer failed, or the tool or its operation ended it.</summary>
/// <param name="OperationId">The operation.</param>
/// <param name="RequestSeq">The request.</param>
/// <param name="ErrorCode">The stable error code, <c>AG1-EGR-&lt;nnn&gt;</c>.</param>
public sealed record EgressFailed(OperationId OperationId, int RequestSeq, string ErrorCode) : EventPayload;
