namespace Ag1.Domain.Ports;

/// <summary>
/// The Host's egress for tier T3, as the Kernel sees it (design spec §5.4, §7.6 "Host-mediated egress",
/// "Component"). A tool in T3 has no socket; its tool host asks the Host to make a request for it, and the Host
/// answers only for an operation whose gate is open. The Kernel opens the gate when the operation has started
/// and closes it when the tool's call has ended.
/// </summary>
public interface IEgressGate
{
    /// <summary>
    /// Opens the gate for one started operation. While it is open, the Host judges and makes that operation's
    /// requests and records each through <paramref name="ledger"/>. Disposing the result closes the gate: every
    /// request of the operation that is still open is stopped and recorded as failed, and only then does the
    /// disposal complete, so that nothing of the operation is recorded after its outcome.
    /// </summary>
    /// <param name="grant">The operation and what its approval showed.</param>
    /// <param name="ledger">Where the operation's requests are recorded, on the session's own stream.</param>
    IAsyncDisposable Open(EgressGrant grant, IEgressLedger ledger);
}
