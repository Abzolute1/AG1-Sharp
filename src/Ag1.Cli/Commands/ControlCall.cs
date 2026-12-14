using Ag1.Cli.Approvals;
using Ag1.Cli.Hosting;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;

namespace Ag1.Cli.Commands;

/// <summary>
/// One host-control request (design spec P3.5 batch 3, S-P3-28): <c>workspace.grant</c>, <c>workspace.revoke</c>
/// or <c>policy.set</c>. The Host asks about it before it applies it; while the request is open its question is
/// shown on the approval screen, or answered from the offline script, and the request ends when the Host has
/// applied or refused it.
/// </summary>
internal static class ControlCall
{
    /// <summary>Sends the request and answers the Host's question about it.</summary>
    /// <param name="context">The command line.</param>
    /// <param name="link">The connection.</param>
    /// <param name="method">The method.</param>
    /// <param name="body">Its body.</param>
    /// <param name="script">The offline answers, if any.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="alwaysAsks">
    /// True for a request that always asks, which is not sent at all where nobody can be asked; false for one that
    /// asks only sometimes (a session's own mode), which is sent and refused by the Host if it would ask.
    /// </param>
    /// <param name="operations">
    /// True for a request whose own operation may be asked about as well: an undo's restore in interactive mode (plan
    /// revision 50, U4). False answers host-control questions only.
    /// </param>
    /// <exception cref="ApprovalBlockedException">Nobody can be asked at this terminal; nothing was changed.</exception>
    /// <exception cref="HostCallException">The Host refused the request, or the change was denied.</exception>
    public static async Task<TResponse> RunAsync<TRequest, TResponse>(CliContext context, HostLink link, string method, TRequest body, ApprovalScript? script, CancellationToken cancellationToken, bool alwaysAsks = true, bool operations = false)
        where TRequest : class
        where TResponse : class
    {
        string blocked = $"this needs your approval, and this terminal cannot be asked (it connects as {link.Status.Role}). Run it at a console. Nothing was changed.";
        if (!link.IsOwner && alwaysAsks)
        {
            throw new ApprovalBlockedException(blocked);
        }

        var approver = new Approver(context, link, script);
        Task<TResponse> call = AskedAsync<TRequest, TResponse>(link, method, body, blocked, cancellationToken);
        while (!call.IsCompleted)
        {
            Task<bool> arrived = link.Events.WaitToReadAsync(CancellationToken.None).AsTask();
            await Task.WhenAny(call, arrived).ConfigureAwait(false);
            while (link.Events.TryRead(out Envelope? envelope))
            {
                if (string.Equals(envelope.Method, UiMethods.ApprovalRequested, StringComparison.Ordinal)
                    && IpcBody.Decode<ApprovalRequestedBody>(envelope.Body) is { } asked
                    && (operations || !string.Equals(asked.Subject, ApprovalSubjects.Operation, StringComparison.Ordinal)))
                {
                    await approver.AnswerAsync(UiMessages.ReadView(asked), static () => { }, asked.HelloRequired == true).ConfigureAwait(false);
                }
            }
        }

        return await call.ConfigureAwait(false);
    }

    /// <summary>The call; a refusal for this connection's role, where nobody can be asked, is the blocked exit (contract 10).</summary>
    private static async Task<TResponse> AskedAsync<TRequest, TResponse>(HostLink link, string method, TRequest body, string blocked, CancellationToken cancellationToken)
        where TRequest : class
        where TResponse : class
    {
        try
        {
            return await link.CallAsync<TRequest, TResponse>(method, body, cancellationToken).ConfigureAwait(false);
        }
        catch (HostCallException refused) when (!link.IsOwner && string.Equals(refused.Code, ErrorCodes.RoleNotPermitted.Value, StringComparison.Ordinal))
        {
            throw new ApprovalBlockedException(blocked, refused);
        }
    }
}
