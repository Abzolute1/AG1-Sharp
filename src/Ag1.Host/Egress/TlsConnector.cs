using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Ag1.Host.Egress;

/// <summary>
/// The real last hop of Host-mediated egress (design spec §7.6, "Test seam" and "Also fixed", revisions 8 and
/// 9): a socket to the address the Host checked, on port 443, and TLS there. The system's trust store decides;
/// TLS 1.2 or later; the name is the SNI and the name the certificate must carry; there is no validation callback,
/// so nothing can accept a certificate. Revocation comes only from what Windows has cached: a certificate known
/// to be revoked is refused, an unknown status does not refuse. Nothing is fetched to build the chain either, so
/// the only connection this makes is the one to the checked address.
/// </summary>
internal sealed class TlsConnector : IEgressConnector
{
    /// <summary>The purpose a server's certificate must be issued for: TLS server authentication.</summary>
    public const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";

    /// <summary>The only port a request reaches (destination rule 1).</summary>
    public const int Port = 443;

    /// <inheritdoc />
    public async Task<Stream> ConnectAsync(IPAddress address, string host, CancellationToken cancellationToken)
    {
        // The secured stream owns the connection, or disposes it when TLS fails.
        return await SecureAsync(await OpenAsync(address, cancellationToken).ConfigureAwait(false), host, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Completes TLS as a client of <paramref name="host"/> over a connected stream, which the result owns.</summary>
    /// <exception cref="AuthenticationException">The handshake failed, or the certificate was refused.</exception>
    public static async Task<Stream> SecureAsync(Stream connected, string host, CancellationToken cancellationToken)
    {
        var tls = new SslStream(connected, leaveInnerStreamOpen: false);
        try
        {
            await tls.AuthenticateAsClientAsync(Options(host), cancellationToken).ConfigureAwait(false);

            // The system chooses the version; one older than TLS 1.2 is refused before anything is sent over it.
            // CA5398 asks that no version be named; plan §7.6 names the oldest one allowed, so the rule is off for
            // this file alone, in .editorconfig (§10.2 allow-list, revision 11).
            if (tls.SslProtocol < SslProtocols.Tls12)
            {
                throw new AuthenticationException("The server agreed only on a TLS version older than 1.2.");
            }

            return tls;
        }
        catch
        {
            await tls.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// The client options of one handshake with <paramref name="host"/>. The versions are the system's, so that a
    /// newer one needs no change here; <see cref="SecureAsync"/> refuses any older than TLS 1.2.
    /// </summary>
    public static SslClientAuthenticationOptions Options(string host) => new()
    {
        TargetHost = host,
        EnabledSslProtocols = SslProtocols.None,
        CertificateRevocationCheckMode = X509RevocationMode.Offline,
        CertificateChainPolicy = ChainPolicy(),
    };

    /// <summary>A connection to <paramref name="address"/> on port 443, which owns its socket; nothing else is connected to.</summary>
    private static async Task<NetworkStream> OpenAsync(IPAddress address, CancellationToken cancellationToken)
    {
        Socket? socket = new(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.NoDelay = true;
            await socket.ConnectAsync(new IPEndPoint(address, Port), cancellationToken).ConfigureAwait(false);
            var network = new NetworkStream(socket, ownsSocket: true);
            socket = null;
            return network;
        }
        finally
        {
            // Owned by the stream once it exists.
            socket?.Dispose();
        }
    }

    /// <summary>
    /// The system's trust store, revocation from the cache only with an unknown status ignored, no download of a
    /// missing certificate, and the server-authentication purpose. One policy per handshake: nothing is shared.
    /// </summary>
    private static X509ChainPolicy ChainPolicy()
    {
        var policy = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.System,
            RevocationMode = X509RevocationMode.Offline,
            RevocationFlag = X509RevocationFlag.ExcludeRoot,
            DisableCertificateDownloads = true,
            VerificationFlags =
                X509VerificationFlags.IgnoreEndRevocationUnknown
                | X509VerificationFlags.IgnoreCertificateAuthorityRevocationUnknown
                | X509VerificationFlags.IgnoreRootRevocationUnknown
                | X509VerificationFlags.IgnoreCtlSignerRevocationUnknown,
        };
        policy.ApplicationPolicy.Add(new Oid(ServerAuthentication));
        return policy;
    }
}
