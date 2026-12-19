using System.Net;
using System.Net.Sockets;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Testing.Providers;
using Ag1.Testing.Secrets;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.Egress;

/// <summary>
/// The Host's egress for providers (design spec P5.4 contract 3, AC-5.09, AC-5.10; plan revision 61,
/// design notes C3), against a loopback fixture server: offline, nothing but a registered fixture is
/// reached, before anything is resolved or opened; an origin outside the scope is refused; every address a name resolves
/// to must be public for a remote profile and loopback for a local one; a key is read from the vault when it is sent and
/// appears in no message; a redirect is handed back, not followed; the body is read as it arrives; a connection that
/// does not come about in 10 s fails.
/// </summary>
public sealed class ProviderEgressTests : IAsyncDisposable
{
    private const string Canary = "canary-key-0123456789abcdef";
    private const string Remote = "https://api.example.com";

    private readonly FixtureServer _server = new();
    private readonly Redactor _redactor = new();
    private readonly ScriptedResolver _resolver = new();
    private readonly InMemoryVault _vault;

    public ProviderEgressTests()
    {
        _vault = new InMemoryVault(_redactor);
        _vault.Set("provider.key", Canary);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    /// <summary>An egress for which every loopback or private origin is the owner's, so that what follows the ownership check is tested.</summary>
    private ProviderEgress Egress(IProviderConnector connector, bool offline = false, TimeProvider? time = null, params string[] fixtures) =>
        new(_resolver, connector, _vault, _redactor, time ?? TimeProvider.System, offline, fixtures, static (_, _) => true);

    private static EgressRequest Post(string url, bool local, params SecretHeader[] secrets) =>
        new("POST", new Uri(url), [new("Content-Type", "application/json")], secrets, Encoding.UTF8.GetBytes("{\"q\":1}"), new EgressScope([new Uri(url).GetLeftPart(UriPartial.Authority)], local));

    [Theory]
    [InlineData(null)]
    [InlineData("x-access-token")]
    public async Task A_changed_vault_value_is_refused_before_connecting_for_either_authentication_scheme(string? basicUser)
    {
        var connector = new Recording(new ProviderConnector());
        ProviderEgress egress = Egress(connector);
        var header = new SecretHeader("Authorization", "provider.key", basicUser is null ? "Bearer " : "Basic ", basicUser)
        {
            ExpectedFingerprint = SecretFingerprint.Of("another account"),
        };

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Post(_server.Origin + "/request", true, header), Ct));
        Assert.Equal(ErrorCodes.SecretUnavailable, refused.Code);
        Assert.DoesNotContain(Canary, refused.Message, StringComparison.Ordinal);
        Assert.Empty(connector.Calls);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task A_local_request_reaches_its_fixture_with_its_key_from_the_vault_and_the_body_is_read_as_it_arrives()
    {
        _server.Answer(FixtureAnswer.EventStream("event: one\ndata: 1\n\n", "event: two\ndata: 2\n\n"));
        var connector = new Recording(new ProviderConnector());
        ProviderEgress egress = Egress(connector);

        await using EgressResponse response = await egress.SendAsync(Post(_server.Origin + "/v1/chat/completions?x=1", local: true, new SecretHeader("Authorization", "provider.key", "Bearer ")), Ct);
        using var reader = new StreamReader(response.Body, Encoding.UTF8);
        string body = await reader.ReadToEndAsync(Ct);

        Assert.Equal((200, "text/event-stream"), (response.Status, response.Header("content-type")));
        Assert.Equal("event: one\ndata: 1\n\nevent: two\ndata: 2\n\n", body);
        FixtureRequest seen = Assert.Single(_server.Requests);
        Assert.Equal(("POST", "/v1/chat/completions?x=1"), (seen.Method, seen.Target));
        Assert.Equal("Bearer " + Canary, seen.Header("Authorization"));
        Assert.Equal("127.0.0.1:" + _server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), seen.Header("Host"));
        Assert.Equal(("ag1s", "application/json", "{\"q\":1}"), (seen.Header("User-Agent"), seen.Header("Content-Type"), Encoding.UTF8.GetString(seen.Body.Span)));
        Assert.Equal((IPAddress.Loopback, _server.Port, false), Assert.Single(connector.Calls));
        Assert.Empty(_resolver.Asked);
    }

    [Fact]
    public async Task A_redirect_is_handed_back_and_not_followed()
    {
        _server.Answer(FixtureAnswer.Text(302, "moved", new KeyValuePair<string, string>("Location", "http://127.0.0.1:1/elsewhere")));
        ProviderEgress egress = Egress(new ProviderConnector());

        await using EgressResponse response = await egress.SendAsync(Post(_server.Origin + "/v1/messages", local: true), Ct);

        Assert.Equal((302, "http://127.0.0.1:1/elsewhere"), (response.Status, response.Header("Location")));
        Assert.Single(_server.Requests);
    }

    [Fact]
    public async Task A_remote_request_reaches_only_a_public_address_over_tls_on_port_443()
    {
        _resolver.Answer("api.example.com", "93.184.215.14", "2606:2800:21f:cb07:6820:80da:af6b:8b2c");
        var connector = new Recording(new ToFixture(_server));
        ProviderEgress egress = Egress(connector);

        await using EgressResponse response = await egress.SendAsync(Post(Remote + "/v1/messages", local: false, new SecretHeader("x-api-key", "provider.key")), Ct);

        Assert.Equal(200, response.Status);
        Assert.Equal((IPAddress.Parse("93.184.215.14"), 443, true), Assert.Single(connector.Calls));
        Assert.Equal(["api.example.com"], _resolver.Asked);
        Assert.Equal(("api.example.com", Canary), (_server.Requests[0].Header("Host"), _server.Requests[0].Header("x-api-key")));
    }

    public static TheoryData<string, string[]> NotPublic => new()
    {
        { "loopback", ["127.0.0.1"] },
        { "a private address among public ones", ["93.184.215.14", "10.0.0.5"] },
        { "link-local", ["169.254.169.254"] },
        { "IPv6 loopback", ["::1"] },
        { "IPv6 unique local", ["fd00::1"] },
    };

    [Theory]
    [MemberData(nameof(NotPublic))]
    public async Task A_remote_name_with_any_address_that_is_not_public_is_refused_before_anything_is_opened(string why, string[] addresses)
    {
        _resolver.Answer("api.example.com", addresses);
        var connector = new Recording(new ToFixture(_server));

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => Egress(connector).SendAsync(Post(Remote + "/v1/messages", local: false, new SecretHeader("x-api-key", "provider.key")), Ct));

        Assert.True(refused.Code == ErrorCodes.ProviderAddressRefused, why);
        Assert.Empty(connector.Calls);
        Assert.Equal(0, _vault.Asked);
    }

    [Fact]
    public async Task A_local_profile_reaches_loopback_only_and_a_literal_address_is_judged_as_a_resolved_one()
    {
        _resolver.Answer("models.lan", "192.168.1.20");
        var connector = new Recording(new ToFixture(_server));
        ProviderEgress egress = Egress(connector);

        Ag1Exception lan = await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Post("http://models.lan:8080/v1/chat/completions", local: true), Ct));
        Ag1Exception literal = await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Post("http://10.1.2.3:8080/v1/chat/completions", local: true), Ct));
        Ag1Exception remoteLiteral = await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Post("https://127.0.0.1/v1/messages", local: false), Ct));

        Assert.Equal((ErrorCodes.ProviderAddressRefused, ErrorCodes.ProviderAddressRefused, ErrorCodes.ProviderAddressRefused), (lan.Code, literal.Code, remoteLiteral.Code));
        Assert.Contains("not loopback", lan.Message, StringComparison.Ordinal);
        Assert.Empty(connector.Calls);
    }

    [Fact]
    public async Task A_loopback_or_private_origin_is_reached_only_when_the_owner_s_store_holds_its_profile()
    {
        // Audit 2026-12-02, P1: a scope never opens the owner's machine or network by itself; the store decides, before anything
        // is resolved, read or opened.
        _resolver.Answer("gpu.lan", "192.168.1.20");
        var connector = new Recording(new ToFixture(_server));
        var asked = new List<(string Origin, bool Private)>();
        var egress = new ProviderEgress(_resolver, connector, _vault, _redactor, TimeProvider.System, offline: false, [], (origin, isPrivate) =>
        {
            asked.Add((origin, isPrivate));
            return string.Equals(origin, "http://gpu.lan:8080", StringComparison.Ordinal) && isPrivate;
        });
        static EgressRequest Private(string url) => new("POST", new Uri(url), [], [new SecretHeader("authorization", "provider.key", "Bearer ")], null, new EgressScope([new Uri(url).GetLeftPart(UriPartial.Authority)], Local: false, Private: true));

        Ag1Exception notOwned = await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Post(_server.Origin + "/v1/chat/completions", local: true, new SecretHeader("authorization", "provider.key", "Bearer ")), Ct));
        Ag1Exception otherPrivate = await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Private("http://other.lan:8080/v1/chat/completions"), Ct));
        Ag1Exception notWithoutStore = await Assert.ThrowsAsync<Ag1Exception>(() => new ProviderEgress(_resolver, connector, _vault, _redactor, TimeProvider.System, offline: false, []).SendAsync(Private("http://gpu.lan:8080/v1/chat/completions"), Ct));

        Assert.All((Ag1Exception[])[notOwned, otherPrivate, notWithoutStore], static refused => Assert.Equal(ErrorCodes.ProviderOriginRefused, refused.Code));
        Assert.Contains("owner's provider store", notOwned.Message, StringComparison.Ordinal);
        Assert.Empty(_resolver.Asked);
        Assert.Empty(connector.Calls);
        Assert.Equal(0, _vault.Asked);

        // The owned private endpoint is reached on its private address, by plain http on its own port.
        await using EgressResponse reached = await egress.SendAsync(Private("http://gpu.lan:8080/v1/chat/completions"), Ct);
        Assert.Equal(200, reached.Status);
        Assert.Equal((IPAddress.Parse("192.168.1.20"), 8080, false), Assert.Single(connector.Calls));
        Assert.Contains(("http://gpu.lan:8080", true), asked);
    }

    public static TheoryData<string, bool> PrivateRanges => new()
    {
        { "10.1.2.3", true },
        { "172.16.0.1", true },
        { "172.31.255.255", true },
        { "192.168.0.10", true },
        { "100.64.0.1", true },
        { "100.127.255.254", true },
        { "fd12:3456::1", true },
        { "::ffff:192.168.1.1", true },
        { "172.32.0.1", false },
        { "100.128.0.1", false },
        { "169.254.169.254", false },
        { "fe80::1", false },
        { "8.8.8.8", false },
        { "2606:4700::1", false },
    };

    [Theory]
    [MemberData(nameof(PrivateRanges))]
    public async Task A_private_profile_reaches_the_owner_s_network_and_loopback_and_nothing_else(string address, bool reached)
    {
        _resolver.Answer("gpu.lan", address);
        var connector = new Recording(new ToFixture(_server));
        var request = new EgressRequest("GET", new Uri("http://gpu.lan:8080/props"), [], [], null, new EgressScope(["http://gpu.lan:8080"], Local: false, Private: true));

        if (reached)
        {
            await using EgressResponse response = await Egress(connector).SendAsync(request, Ct);
            Assert.Single(connector.Calls);
        }
        else
        {
            Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => Egress(connector).SendAsync(request, Ct));
            Assert.Equal(ErrorCodes.ProviderAddressRefused, refused.Code);
            Assert.Empty(connector.Calls);
        }
    }

    [Fact]
    public async Task An_origin_outside_the_scope_or_of_the_wrong_scheme_or_port_is_refused_before_it_is_resolved()
    {
        var connector = new Recording(new ToFixture(_server));
        ProviderEgress egress = Egress(connector);
        var scoped = new EgressScope([Remote], Local: false);
        EgressRequest Request(string url, EgressScope scope) => new("GET", new Uri(url), [], [], null, scope);

        Ag1Exception[] refused =
        [
            await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Request("https://other.example.com/v1", scoped), Ct)),
            await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Request("http://api.example.com/v1", new EgressScope(["http://api.example.com"], Local: false)), Ct)),
            await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Request("https://api.example.com:8443/v1", new EgressScope(["https://api.example.com:8443"], Local: false)), Ct)),
            await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Request("ftp://127.0.0.1/x", new EgressScope(["ftp://127.0.0.1"], Local: true)), Ct)),
            await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Request("https://user:pw@api.example.com/v1", scoped), Ct)),
        ];

        Assert.All(refused, static failure => Assert.Equal(ErrorCodes.ProviderOriginRefused, failure.Code));
        Assert.Empty(_resolver.Asked);
        Assert.Empty(connector.Calls);
    }

    [Fact]
    public async Task Offline_nothing_but_a_registered_loopback_fixture_is_reached_and_nothing_is_resolved_or_opened_first()
    {
        _resolver.Answer("api.example.com", "93.184.215.14");
        var connector = new Recording(new ProviderConnector());
        ProviderEgress egress = Egress(connector, offline: true, fixtures: _server.Origin);

        Ag1Exception remote = await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Post(Remote + "/v1/messages", local: false), Ct));
        Ag1Exception unregistered = await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Post("http://127.0.0.1:1/v1/chat/completions", local: true), Ct));
        await using EgressResponse fixture = await egress.SendAsync(Post(_server.Origin + "/v1/chat/completions", local: true), Ct);

        Assert.Equal((ErrorCodes.OfflineViolation, ErrorCodes.OfflineViolation), (remote.Code, unregistered.Code));
        Assert.Contains("AG1S_OFFLINE=1", remote.Message, StringComparison.Ordinal);
        Assert.Empty(_resolver.Asked);
        Assert.Equal(200, fixture.Status);
        Assert.Equal((IPAddress.Loopback, _server.Port, false), Assert.Single(connector.Calls));
        Assert.All(
            (string[])["http://localhost:8080", "http://10.0.0.1:8080", "http://127.0.0.1:8080/path", "not an origin"],
            fixture => Assert.Throws<ArgumentException>(() => Egress(connector, offline: true, fixtures: fixture)));
    }

    [Fact]
    public async Task A_key_the_vault_does_not_hold_stops_the_request_before_it_is_connected()
    {
        var connector = new Recording(new ProviderConnector());

        Ag1Exception missing = await Assert.ThrowsAsync<Ag1Exception>(() => Egress(connector).SendAsync(Post(_server.Origin + "/v1", local: true, new SecretHeader("Authorization", "absent.key", "Bearer ")), Ct));

        Assert.Equal(ErrorCodes.SecretUnavailable, missing.Code);
        Assert.Contains("absent.key", missing.Message, StringComparison.Ordinal);
        Assert.Empty(connector.Calls);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task No_key_appears_in_any_message_even_one_a_failing_part_puts_there()
    {
        // A resolver and a connector whose failures quote the key, as a careless library might.
        var quoting = new ScriptedResolver();
        var egress = new ProviderEgress(new Quoting(quoting), new Failing(new IOException("refused with Bearer " + Canary)), _vault, _redactor, TimeProvider.System, offline: false, []);
        quoting.Answer("api.example.com", "93.184.215.14");

        Ag1Exception connect = await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Post(Remote + "/v1/messages", local: false, new SecretHeader("x-api-key", "provider.key")), Ct));
        Ag1Exception resolve = await Assert.ThrowsAsync<Ag1Exception>(() => egress.SendAsync(Post("https://other.example.com/v1/messages", local: false), Ct));

        Assert.Equal((ErrorCodes.ProviderConnectFailed, ErrorCodes.ProviderConnectFailed), (connect.Code, resolve.Code));
        Assert.All((Ag1Exception[])[connect, resolve], static failure =>
        {
            Assert.DoesNotContain(Canary, failure.ToString(), StringComparison.Ordinal);
            Assert.Null(failure.InnerException);
        });
        Assert.Contains("[redacted]", connect.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_connection_that_does_not_come_about_within_10_s_fails()
    {
        var time = new FakeTimeProvider();
        var hanging = new Hanging();
        ProviderEgress egress = Egress(hanging, time: time);

        Task<EgressResponse> sent = egress.SendAsync(Post(_server.Origin + "/v1", local: true), Ct);
        await hanging.Entered.Task.WaitAsync(Ct);
        time.Advance(TimeSpan.FromSeconds(9));
        Assert.False(sent.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));

        Ag1Exception failed = await Assert.ThrowsAsync<Ag1Exception>(() => sent.WaitAsync(TimeSpan.FromSeconds(30), Ct));
        Assert.Equal(ErrorCodes.ProviderConnectFailed, failed.Code);
        Assert.Contains("within 10 s", failed.Message, StringComparison.Ordinal);
    }

    /// <summary>Remembers each connection asked for and makes it with the inner connector.</summary>
    private sealed class Recording(IProviderConnector inner) : IProviderConnector
    {
        public List<(IPAddress Address, int Port, bool Secure)> Calls { get; } = [];

        public Task<Stream> ConnectAsync(IPAddress address, int port, string host, bool secure, CancellationToken cancellationToken)
        {
            Calls.Add((address, port, secure));
            return inner.ConnectAsync(address, port, host, secure, cancellationToken);
        }
    }

    /// <summary>Leads every connection to the fixture server, plain: what is tested is where the egress sends and what.</summary>
    private sealed class ToFixture(FixtureServer server) : IProviderConnector
    {
        public Task<Stream> ConnectAsync(IPAddress address, int port, string host, bool secure, CancellationToken cancellationToken) =>
            new ProviderConnector().ConnectAsync(IPAddress.Loopback, server.Port, host, secure: false, cancellationToken);
    }

    private sealed class Failing(Exception failure) : IProviderConnector
    {
        public Task<Stream> ConnectAsync(IPAddress address, int port, string host, bool secure, CancellationToken cancellationToken) => Task.FromException<Stream>(failure);
    }

    private sealed class Hanging : IProviderConnector
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<Stream> ConnectAsync(IPAddress address, int port, string host, bool secure, CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using (cancellationToken.Register(() => never.TrySetCanceled(cancellationToken)))
            {
                await never.Task;
            }

            throw new InvalidOperationException("unreachable");
        }
    }

    /// <summary>A resolver whose failure for an unknown name quotes the key.</summary>
    private sealed class Quoting(ScriptedResolver inner) : IEgressResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
            string.Equals(host, "api.example.com", StringComparison.Ordinal)
                ? inner.ResolveAsync(host, cancellationToken)
                : throw new SocketException((int)SocketError.HostNotFound, "no such host; key " + Canary);
    }
}
