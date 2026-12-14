using Ag1.Domain.Primitives;

namespace Ag1.Domain.Ports;

/// <summary>
/// Records the requests of one operation, journal-first, on its session's stream (design spec §7.6, "What is
/// journaled"; §7.3.4). A request is recorded before its name is resolved, and exactly one of the three other
/// calls closes it. Each call is one durable batch and returns when the journal has accepted it; calls may come
/// from several requests at once and are written one after another.
/// </summary>
public interface IEgressLedger
{
    /// <summary>Records <c>egress.requested</c> and returns the request's number within the operation, from 1.</summary>
    /// <param name="method"><c>GET</c>, <c>HEAD</c> or <c>POST</c>.</param>
    /// <param name="origin">The origin of the URL, as the URL names it.</param>
    /// <param name="urlSha256">The digest of the URL, which is stored as a blob.</param>
    /// <param name="bodyBytes">The length of the request body; 0 when there is none.</param>
    /// <param name="bodySha256">The digest of the request body, which is stored as a blob; null when there is none.</param>
    ValueTask<int> RequestedAsync(string method, string origin, Sha256Digest urlSha256, long bodyBytes, Sha256Digest? bodySha256);

    /// <summary>Records <c>egress.denied</c>: a rule refused the request and nothing was sent.</summary>
    /// <param name="requestSeq">The request.</param>
    /// <param name="reason">The name of the error, such as <c>EgressPrivateAddress</c>.</param>
    /// <param name="address">The address that was the reason, when one was.</param>
    ValueTask DeniedAsync(int requestSeq, string reason, string? address);

    /// <summary>
    /// Records <c>egress.completed</c> and, in the same batch, that the session has taken in content from
    /// <paramref name="origin"/> (<c>session.tainted</c>, source <c>web:</c> and the origin).
    /// </summary>
    /// <param name="requestSeq">The request.</param>
    /// <param name="origin">The origin the content came from.</param>
    /// <param name="status">The HTTP status.</param>
    /// <param name="remoteAddress">The address the Host connected to, which is the one it checked.</param>
    /// <param name="responseSha256">The digest of the response body as handed over, which is stored as a blob.</param>
    /// <param name="responseBytes">Its length.</param>
    /// <param name="truncated">Whether it was cut at the most the tool would take.</param>
    ValueTask CompletedAsync(int requestSeq, string origin, int status, string remoteAddress, Sha256Digest responseSha256, long responseBytes, bool truncated);

    /// <summary>Records <c>egress.failed</c>: the connection or the transfer failed, or the request was stopped.</summary>
    /// <param name="requestSeq">The request.</param>
    /// <param name="errorCode">The stable error code, <c>AG1-EGR-&lt;nnn&gt;</c>.</param>
    ValueTask FailedAsync(int requestSeq, string errorCode);
}
