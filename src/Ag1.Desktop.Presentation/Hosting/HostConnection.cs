using Ag1.Contracts.Ipc;
using Ag1.Domain.Ports;

namespace Ag1.Desktop.Presentation.Hosting;

/// <summary>
/// One connection to the Host: the handshake of <see cref="RpcClient"/>, the Host's status, requests, and the events it
/// pushes, handed to <c>onEvent</c> on the connection's own thread. It holds nothing of its own: every answer is the
/// Host's (contract 1).
/// </summary>
public sealed class HostConnection : IAsyncDisposable
{
    private readonly RpcClient _rpc;

    private HostConnection(RpcClient rpc, HostStatusBody status)
    {
        _rpc = rpc;
        Status = status;
    }

    /// <summary>What the Host said about itself and this connection when it was opened.</summary>
    public HostStatusBody Status { get; }

    /// <summary>Completes when the connection ends, whichever side ended it.</summary>
    public Task Completion => _rpc.Completion;

    /// <summary>Whether the Host accepted this connection as an owner; the desktop asks for it only from slice 4 on (C4).</summary>
    public bool IsOwner => string.Equals(Status.Role, IpcProtocol.OwnerRole, StringComparison.Ordinal);

    /// <summary>Opens a connection over <paramref name="stream"/> with <paramref name="role"/>, then reads the Host's status.</summary>
    /// <exception cref="HostCallException">The Host refused the status call or the connection ended.</exception>
    public static async Task<HostConnection> OpenAsync(Stream stream, string role, string buildId, Func<Envelope, ValueTask> onEvent, CancellationToken cancellationToken)
    {
        RpcClient rpc = await RpcClient.ConnectAsync(stream, role, buildId, new CryptoRandomSource(), onEvent, cancellationToken).ConfigureAwait(false);
        try
        {
            HostStatusBody status = await rpc.CallAsync<EmptyBody, HostStatusBody>(UiMethods.HostStatus, new EmptyBody(), cancellationToken).ConfigureAwait(false);
            return new HostConnection(rpc, status);
        }
        catch
        {
            await rpc.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Called, on the connection's thread, with the code of every request the Host answered with an error, whoever sent it: the
    /// shell reads the Host's status again after a journal's error (audit J1, J4). The request's own caller still receives the error.
    /// </summary>
    public Action<string>? Refused { get; set; }

    /// <summary>Sends a request and returns the body of its response.</summary>
    /// <exception cref="HostCallException">The Host answered with an error, or the connection ended.</exception>
    public async Task<TResponse> CallAsync<TRequest, TResponse>(string method, TRequest body, CancellationToken cancellationToken)
        where TRequest : class
        where TResponse : class
    {
        try
        {
            return await _rpc.CallAsync<TRequest, TResponse>(method, body, cancellationToken).ConfigureAwait(false);
        }
        catch (HostCallException refused) when (refused.Code.Length > 0)
        {
            Refused?.Invoke(refused.Code);
            throw;
        }
    }

    public ValueTask DisposeAsync() => _rpc.DisposeAsync();
}
