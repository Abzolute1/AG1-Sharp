using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;

namespace Ag1.Host.Tests.Egress;

/// <summary>
/// The real connector of design spec §7.6 (revisions 8 and 9), as far as a test may see it without the
/// network: what each handshake asks for, and that a peer which does not complete TLS is a connection that did not
/// come about. No test completes TLS: that would need a trusted key in the user's profile ("Test seam").
/// </summary>
public sealed class TlsConnectorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_handshake_names_the_host_and_leaves_no_way_to_accept_a_certificate()
    {
        SslClientAuthenticationOptions options = TlsConnector.Options("example.com");

        // The system chooses the version; the connector refuses one older than TLS 1.2 after the handshake.
        Assert.Equal("example.com", options.TargetHost);
        Assert.Equal(SslProtocols.None, options.EnabledSslProtocols);
        Assert.Null(options.RemoteCertificateValidationCallback);
        Assert.Null(options.LocalCertificateSelectionCallback);
        Assert.Null(options.ClientCertificates);
        Assert.Equal(X509RevocationMode.Offline, options.CertificateRevocationCheckMode);
    }

    [Fact]
    public void The_chain_is_built_from_the_system_store_and_the_cache_alone()
    {
        X509ChainPolicy policy = TlsConnector.Options("example.com").CertificateChainPolicy!;

        Assert.Equal(X509ChainTrustMode.System, policy.TrustMode);
        Assert.Equal((X509RevocationMode.Offline, X509RevocationFlag.ExcludeRoot), (policy.RevocationMode, policy.RevocationFlag));
        Assert.True(policy.DisableCertificateDownloads);
        Assert.Empty(policy.CustomTrustStore);
        Assert.Empty(policy.ExtraStore);
        Assert.Equal(TlsConnector.ServerAuthentication, Assert.Single(policy.ApplicationPolicy.Cast<System.Security.Cryptography.Oid>()).Value);

        // An unknown revocation status does not refuse; nothing else is ignored, a known revocation least of all.
        Assert.Equal(
            X509VerificationFlags.IgnoreEndRevocationUnknown | X509VerificationFlags.IgnoreCertificateAuthorityRevocationUnknown
            | X509VerificationFlags.IgnoreRootRevocationUnknown | X509VerificationFlags.IgnoreCtlSignerRevocationUnknown,
            policy.VerificationFlags);
    }

    [Fact]
    public void Each_handshake_has_a_policy_of_its_own()
    {
        Assert.NotSame(TlsConnector.Options("example.com").CertificateChainPolicy, TlsConnector.Options("example.com").CertificateChainPolicy);
    }

    [Fact]
    public async Task A_peer_that_does_not_complete_TLS_is_refused()
    {
        await using var server = new PlainPeer();
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync(IPAddress.Loopback, server.Port, Ct);

        Exception refused = await Assert.ThrowsAnyAsync<Exception>(async () => await TlsConnector.SecureAsync(client.GetStream(), "example.com", Ct));

        Assert.True(refused is AuthenticationException or IOException, refused.GetType().Name);
    }

    [Fact]
    public async Task Through_the_egress_a_failed_handshake_is_a_connection_that_did_not_come_about()
    {
        await using var server = new PlainPeer();
        using var connector = new TlsOverLoopback(server);
        var egress = new PinnedHttpEgress(connector);
        Assert.True(EgressDestination.TryParse("https://example.com/", out EgressDestination destination));

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(destination, IPAddress.Parse(EgressBench.Public), "GET", [], null, 1024, Ct));

        Assert.Equal(ErrorCodes.EgressConnectFailed, refused.Code);
    }

    /// <summary>The real handshake over a connection to a loopback peer that speaks plain HTTP.</summary>
    /// <remarks>What it opens is its own and is closed when it is disposed.</remarks>
    private sealed class TlsOverLoopback(PlainPeer server) : IEgressConnector, IDisposable
    {
        private readonly List<IDisposable> _opened = [];

        public async Task<Stream> ConnectAsync(IPAddress address, string host, CancellationToken cancellationToken)
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            _opened.Add(socket);
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, server.Port), cancellationToken);
            var network = new NetworkStream(socket, ownsSocket: false);
            _opened.Add(network);
            return await TlsConnector.SecureAsync(network, host, cancellationToken);
        }

        public void Dispose()
        {
            foreach (IDisposable opened in _opened)
            {
                opened.Dispose();
            }
        }
    }
}
