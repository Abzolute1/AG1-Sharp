using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;

namespace Ag1.Host.Egress;

/// <summary>
/// The Host's egress for providers (design spec P5.4 contract 3; plan revision 61, design notes
/// C3). In this order, and before anything is opened:
/// <list type="number">
/// <item><description>offline, only a registered loopback fixture may be reached (<c>OfflineViolation</c>);</description></item>
/// <item><description>the origin must be one the request's scope allows: <c>https</c> on port 443 for a remote profile,
/// <c>http</c> or <c>https</c> for a local or private one, which must also be the endpoint of a profile the owner's provider store
/// holds (audit 2026-12-02, P1);</description></item>
/// <item><description>the name is resolved once, and every address must be public (remote), loopback (local), or private or
/// loopback (private);</description></item>
/// <item><description>the secret headers are read from the vault.</description></item>
/// </list>
/// Then the request is sent through <see cref="PinnedHttpEgress.StreamAsync"/> on the origin's pooled handler (audit 2026-12-02,
/// P10), whose connections go to a checked address only, each attempt within 10 s, every checked address tried in turn (P5).
/// Every message raised here passes the redactor, and no header value is put in one.
/// </summary>
internal sealed class ProviderEgress : IEgressClient
{
    /// <summary>The longest a connection may take to come about.</summary>
    public static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(10);

    private readonly IEgressResolver _resolver;
    private readonly IProviderConnector _connector;
    private readonly ISecretVault _vault;
    private readonly Redactor _redactor;
    private readonly TimeProvider _time;
    private readonly bool _offline;
    private readonly HashSet<string> _fixtures;
    private readonly Func<string, bool, bool> _owned;
    private readonly ProviderPool _pool;

    /// <summary>An egress that resolves, connects and reads keys through these, and redacts with <paramref name="redactor"/>.</summary>
    /// <param name="resolver">Resolves a name once.</param>
    /// <param name="connector">Connects to a checked address.</param>
    /// <param name="vault">Holds the keys.</param>
    /// <param name="redactor">Redacts every message raised.</param>
    /// <param name="time">The clock of the connection limit.</param>
    /// <param name="offline">Whether <c>AG1S_OFFLINE=1</c>.</param>
    /// <param name="fixtures">The loopback origins a test registered; offline, nothing else is reached. The installed Host gives none.</param>
    /// <param name="owned">
    /// Whether an origin, on loopback or (with its second argument) on the owner's network, is the endpoint of a profile the owner's
    /// provider store holds (audit 2026-12-02, P1). Only such an origin, or a registered fixture, is reached on an address that is not
    /// public, whatever a request's scope says; without it none is.
    /// </param>
    /// <param name="pool">The pooled connections (P10), which the Host disposes when it stops; a pool of its own otherwise.</param>
    /// <exception cref="ArgumentException">A fixture is not an origin on a loopback address literal.</exception>
    public ProviderEgress(IEgressResolver resolver, IProviderConnector connector, ISecretVault vault, Redactor redactor, TimeProvider time, bool offline, IReadOnlyList<string> fixtures, Func<string, bool, bool>? owned = null, ProviderPool? pool = null)
    {
        _owned = owned ?? (static (_, _) => false);
        _pool = pool ?? new ProviderPool(time);
        _resolver = resolver;
        _connector = connector;
        _vault = vault;
        _redactor = redactor;
        _time = time;
        _offline = offline;
        foreach (string fixture in fixtures)
        {
            if (!Uri.TryCreate(fixture, UriKind.Absolute, out Uri? uri) || !string.Equals(uri.GetLeftPart(UriPartial.Authority), fixture, StringComparison.Ordinal)
                || !IPAddress.TryParse(uri.IdnHost, out IPAddress? address) || !IPAddress.IsLoopback(address))
            {
                throw new ArgumentException($"A fixture is an origin on a loopback address, such as http://127.0.0.1:8080; '{fixture}' is not.", nameof(fixtures));
            }
        }

        _fixtures = new HashSet<string>(fixtures, StringComparer.Ordinal);
    }

    /// <inheritdoc />
    public async Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Uri uri = request.Uri;
        (string origin, IReadOnlyList<IPAddress> addresses) = await CheckAsync(request, cancellationToken).ConfigureAwait(false);
        bool https = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal);

        // 4. The keys, read now and from the vault alone.
        List<KeyValuePair<string, string>> headers = [.. request.Headers];
        foreach (SecretHeader secret in request.SecretHeaders)
        {
            using SecretValue? value = await _vault.TryGetAsync(secret.SecretRef, cancellationToken).ConfigureAwait(false)
                ?? throw Refused(ErrorCodes.SecretUnavailable, $"The vault holds no secret '{secret.SecretRef}', so nothing was sent.");
            if (secret.ExpectedFingerprint is { } expected
                && !string.Equals(expected, value.Use(static span => SecretFingerprint.Of(span)), StringComparison.Ordinal))
            {
                throw Refused(ErrorCodes.SecretUnavailable, "The saved credential changed while the request was waiting. Nothing was sent.");
            }

            string user = secret.BasicUser ?? string.Empty;
            headers.Add(new KeyValuePair<string, string>(secret.Name, secret.Prefix + (secret.BasicUser is null ? value.Use(static span => new string(span)) : value.Use(span => Basic(user, span)))));
        }

        // The origin's pooled handler, while the address it is pinned to is among those just checked (P10); a new one tries each
        // checked address in turn (P5). Every connection it makes goes to a checked address, through the connector.
        ProviderPool.Lease lease = _pool.Rent(origin, addresses, (address, token) => ConnectAsync(address, uri, https, token));
        try
        {
            return await PinnedHttpEgress.StreamAsync(lease, AuthorityOf(uri), uri.PathAndQuery, request.Method, headers, request.Body, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is HttpRequestException or IOException or Ag1Exception && !cancellationToken.IsCancellationRequested)
        {
            lease.Dispose();
            if (failed.InnerException is Ag1Exception refused)
            {
                // What the connector's limit raised, already redacted.
                throw refused;
            }

            throw failed switch
            {
                Ag1Exception own => own,
                HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } => Refused(ErrorCodes.ProviderConnectFailed, $"No connection to {origin} came about ({failed.GetType().Name}: {failed.Message})."),
                _ => Refused(ErrorCodes.ProviderTransferFailed, $"The request to {origin} or its answer failed ({failed.GetType().Name}: {failed.Message})."),
            };
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary>The credentials of HTTP basic authentication: the base64 of the user, a colon and the secret, the bytes cleared after.</summary>
    internal static string Basic(string user, ReadOnlySpan<char> secret)
    {
        byte[] bytes = new byte[System.Text.Encoding.UTF8.GetByteCount(user) + 1 + System.Text.Encoding.UTF8.GetByteCount(secret)];
        try
        {
            int at = System.Text.Encoding.UTF8.GetBytes(user, bytes);
            bytes[at] = (byte)':';
            _ = System.Text.Encoding.UTF8.GetBytes(secret, bytes.AsSpan(at + 1));
            return Convert.ToBase64String(bytes);
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    /// <summary>The request's host, with its port when that is not the scheme's, as the <c>Host</c> header names it.</summary>
    private static string AuthorityOf(Uri uri)
    {
        string host = uri.HostNameType == UriHostNameType.IPv6 ? "[" + uri.IdnHost + "]" : uri.IdnHost;
        return uri.IsDefaultPort ? host : host + ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Steps 1 to 3: the request's origin and the addresses it may be sent to, every one checked; a refusal otherwise.</summary>
    private async Task<(string Origin, IReadOnlyList<IPAddress> Addresses)> CheckAsync(EgressRequest request, CancellationToken cancellationToken)
    {
        Uri uri = request.Uri;
        if (!uri.IsAbsoluteUri || uri.UserInfo.Length > 0)
        {
            throw Refused(ErrorCodes.ProviderOriginRefused, "A provider's request goes to an absolute URI without user information.");
        }

        string origin = uri.GetLeftPart(UriPartial.Authority);

        // 1. Offline, a request reaches a registered loopback fixture or nothing: no name is resolved, no socket opened.
        if (_offline && !_fixtures.Contains(origin))
        {
            throw Refused(ErrorCodes.OfflineViolation, $"Offline (AG1S_OFFLINE=1): {origin} is not a registered loopback fixture, so nothing was sent.");
        }

        // 2. The origin must be the profile's, with the scheme and port its kind allows. One that is not public must be the
        // endpoint of a profile the owner stored, or a test's fixture: a scope alone never opens the owner's machine or network (P1).
        bool https = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal);
        EgressScope scope = request.Scope;
        bool schemeFits = scope.SelfHosted ? https || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal) : https && uri.Port == 443;
        if (!schemeFits || !scope.Origins.Contains(origin, StringComparer.Ordinal) || (scope.Local && scope.Private))
        {
            throw Refused(ErrorCodes.ProviderOriginRefused, $"{origin} is not an origin this provider may reach.");
        }

        if (scope.SelfHosted && !_fixtures.Contains(origin) && !_owned(origin, scope.Private))
        {
            throw Refused(ErrorCodes.ProviderOriginRefused, $"{origin} is not the endpoint of a {(scope.Private ? "private" : "local")} profile in the owner's provider store, so nothing was sent.");
        }

        // 3. One resolution; every address it gives must be of the profile's kind.
        IReadOnlyList<IPAddress> addresses = await ResolveAsync(uri, cancellationToken).ConfigureAwait(false);
        if (addresses.FirstOrDefault(address => !Allowed(address, scope)) is { } refused)
        {
            throw Refused(
                ErrorCodes.ProviderAddressRefused,
                scope.Local ? $"{uri.IdnHost} resolves to {refused}, which is not loopback; a local provider is reached on loopback only."
                : scope.Private ? $"{uri.IdnHost} resolves to {refused}, which is not a private address; a private provider is reached on the owner's network only."
                : $"{uri.IdnHost} resolves to {refused}, which is not public ({EgressAddressRules.RefusedRangeOf(refused.GetAddressBytes())}).");
        }

        return (origin, addresses);
    }

    private static bool Allowed(IPAddress address, EgressScope scope) =>
        scope.Local ? IPAddress.IsLoopback(address)
        : scope.Private ? IPAddress.IsLoopback(address) || PrivateAddresses.IsPrivate(address)
        : EgressAddressRules.IsPublic(address.GetAddressBytes());

    /// <summary>The URI's addresses: a literal as it stands, a name as the resolver answers it once.</summary>
    private async Task<IReadOnlyList<IPAddress>> ResolveAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(uri.IdnHost, out IPAddress? literal))
        {
            return [literal];
        }

        IReadOnlyList<IPAddress> addresses;
        try
        {
            addresses = await _resolver.ResolveAsync(uri.IdnHost, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is SocketException or IOException or ArgumentException && !cancellationToken.IsCancellationRequested)
        {
            throw Refused(ErrorCodes.ProviderConnectFailed, $"{uri.IdnHost} could not be resolved ({failed.GetType().Name}: {failed.Message}).");
        }

        return addresses.Count > 0 ? addresses : throw Refused(ErrorCodes.ProviderConnectFailed, $"{uri.IdnHost} has no address.");
    }

    /// <summary>Connects to the checked address within <see cref="ConnectLimit"/>.</summary>
    private async ValueTask<Stream> ConnectAsync(IPAddress address, Uri uri, bool secure, CancellationToken cancellationToken)
    {
        using var limit = new CancellationTokenSource(ConnectLimit, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            return await _connector.ConnectAsync(address, uri.Port, uri.IdnHost, secure, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw Refused(ErrorCodes.ProviderConnectFailed, $"No connection to {address} came about within {ConnectLimit.TotalSeconds:0} s.");
        }
    }

    /// <summary>A refusal or failure whose message has passed the redactor.</summary>
    private Ag1Exception Refused(ErrorCode code, string message) => new(code, _redactor.Redact(message));
}
