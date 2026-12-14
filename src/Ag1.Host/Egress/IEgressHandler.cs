using System.Text.Json;
using Ag1.Contracts.Ipc;

namespace Ag1.Host.Egress;

/// <summary>
/// What a tool host's connection hands the egress service (design spec §7.5, "ToolHost → Host methods"): the
/// requests it reads, to be answered on the same connection, and the cancellations.
/// </summary>
internal interface IEgressHandler
{
    /// <summary>
    /// Answers one <c>egress.fetch</c>: with a response and the body's chunks, or with an error envelope. Never
    /// throws; a failure to send the answer is the connection's to notice.
    /// </summary>
    /// <param name="caller">The tool host that asked.</param>
    /// <param name="requestId">The id of its request.</param>
    /// <param name="body">The request's body.</param>
    /// <param name="send">Writes one envelope to the tool host.</param>
    Task FetchAsync(EgressCaller caller, ulong requestId, JsonElement? body, Func<Envelope, ValueTask> send);

    /// <summary>Stops the request an <c>egress.cancel</c> names. It has no answer; the request answers for itself.</summary>
    void Cancel(EgressCaller caller, JsonElement? body);
}
