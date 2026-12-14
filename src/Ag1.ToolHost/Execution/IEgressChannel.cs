using Ag1.Contracts.Ipc;

namespace Ag1.ToolHost.Execution;

/// <summary>
/// The one way a tool in tier T3 reaches the network (design spec §7.5, "ToolHost → Host methods"; §7.6): it
/// asks the Host to make a request for it. The tool host holds no socket of its own.
/// </summary>
internal interface IEgressChannel
{
    /// <summary>
    /// Sends one <c>egress.fetch</c> and returns the Host's answer: the response with the whole body, or the
    /// refusal. Cancelling sends <c>egress.cancel</c> and stops waiting.
    /// </summary>
    Task<EgressOutcome> FetchAsync(EgressFetchBody fetch, CancellationToken cancellationToken);
}
