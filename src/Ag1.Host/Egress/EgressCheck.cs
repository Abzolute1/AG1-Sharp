using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;

namespace Ag1.Host.Egress;

/// <summary>
/// The live check of design spec §7.6, "Test seam" (revision 8): <c>ag1s-host --egress-check &lt;url&gt;</c> makes
/// one <c>GET</c> through the real resolver and connector and prints the status, the remote address, the byte
/// count and the digest. It writes no journal and opens no pipe. The destination rules 1 to 3 hold as for a tool;
/// there is no operation, so the allow-list does not apply. Only the owner runs it, by hand: no gate, no test and no
/// implementing run starts it. Tests reach this class with the seams of the tests, never the real ones.
/// </summary>
internal sealed class EgressCheck
{
    /// <summary>The option that asks for it.</summary>
    public const string Option = "--egress-check";

    private const int Refused = 1;

    private readonly IEgressResolver _resolver;
    private readonly PinnedHttpEgress _http;

    public EgressCheck(IEgressResolver resolver, IEgressConnector connector)
    {
        _resolver = resolver;
        _http = new PinnedHttpEgress(connector);
    }

    /// <summary>Makes the one request and reports it. Returns 0 when an answer came, whatever its status, and 1 otherwise.</summary>
    /// <param name="target">The URL, as the owner typed it.</param>
    /// <param name="output">Where the report goes.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    public async Task<int> RunAsync(string target, TextWriter output, CancellationToken cancellationToken)
    {
        if (!EgressDestination.TryParse(target, out EgressDestination destination))
        {
            return await RefuseAsync(output, ErrorCodes.EgressRequestInvalid, "that is not a URL this check can request").ConfigureAwait(false);
        }

        if (destination.Refusal() is { } rule)
        {
            return await RefuseAsync(output, rule, "destination rules 1 and 2: https on port 443, to a public name").ConfigureAwait(false);
        }

        IReadOnlyList<IPAddress> addresses;
        try
        {
            addresses = await _resolver.ResolveAsync(destination.Host, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception unresolved) when (unresolved is SocketException or IOException or ArgumentException)
        {
            addresses = [];
        }

        if (addresses.Count == 0)
        {
            return await RefuseAsync(output, ErrorCodes.EgressNameNotResolved, destination.Host).ConfigureAwait(false);
        }

        if (addresses.FirstOrDefault(static address => !EgressAddressRules.IsPublic(address.GetAddressBytes())) is { } notPublic)
        {
            return await RefuseAsync(output, ErrorCodes.EgressPrivateAddress, notPublic.ToString()).ConfigureAwait(false);
        }

        EgressExchange exchange;
        try
        {
            exchange = await _http.SendAsync(destination, addresses[0], "GET", [], null, EgressRequestRules.MaxResponseBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (Ag1Exception failed) when (failed.Code == ErrorCodes.EgressConnectFailed || failed.Code == ErrorCodes.EgressTransferFailed)
        {
            // The innermost reason is the one that says why: for TLS, the status of the certificate's chain.
            return await RefuseAsync(output, failed.Code, failed.GetBaseException().Message).ConfigureAwait(false);
        }

        await output.WriteAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"status     {exchange.Status}\naddress    {addresses[0]}\nbytes      {exchange.Body.Length}{(exchange.Truncated ? " (cut at the most a request may take)" : string.Empty)}\nsha256     {Sha256Digest.Compute(exchange.Body)}\n")).ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> RefuseAsync(TextWriter output, ErrorCode code, string detail)
    {
        await output.WriteAsync($"refused    {code.Value}: {detail}\n").ConfigureAwait(false);
        return Refused;
    }
}
