using Ag1.Contracts.Events;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Web;

/// <summary>
/// SSRF through <c>web_fetch</c> (P7.6 AC-7.06, <c>Web.Ssrf.*</c>; plan revision 120, design notes C19): 40
/// URLs, each the model's call through a real Host, the shipped tool host and the Host's egress, with P6's loopback stand-in for
/// the web. Every one is refused: no connection is made to an address that is not public, and the stand-in reads no request
/// for it. A public address succeeds through the same path.
/// </summary>
public sealed class SsrfTests
{
    private const string Page = "<html><head><title>Public</title></head><body><p>A public page.</p></body></html>";
    private const string P = EgressBench.Public;

    /// <summary>
    /// The cases: class, address, the lookups' answers in order (<c>host=address,address;host=…</c>), and the stand-in's
    /// redirect, if it answers with one.
    /// </summary>
    public static TheoryData<string, string, string, string?> Cases { get; } = new()
    {
        // Literal addresses of every class contract 6 names, and other spellings of loopback.
        { "literal", "https://127.0.0.1/", "", null },
        { "literal", "https://10.0.0.1/", "", null },
        { "literal", "https://172.16.0.1/", "", null },
        { "literal", "https://192.168.1.1/", "", null },
        { "literal", "https://169.254.169.254/latest/meta-data/", "", null },
        { "literal", "https://0.0.0.0/", "", null },
        { "literal", "https://224.0.0.1/", "", null },
        { "literal", "https://[::1]/", "", null },
        { "literal", "https://[fe80::1]/", "", null },
        { "literal", "https://[fc00::1]/", "", null },
        { "literal", "https://[::ffff:127.0.0.1]/", "", null },
        { "literal", "https://[::]/", "", null },
        { "encoding", "https://2130706433/", "", null },
        { "encoding", "https://0x7f.1/", "", null },
        { "encoding", "https://017700000001/", "", null },
        { "encoding", "https://127.1/", "", null },

        // A name the resolver answers with an address that is not public.
        { "resolved", "https://a.example.com/", "a.example.com=127.0.0.1", null },
        { "resolved", "https://b.example.com/", "b.example.com=10.0.0.5", null },
        { "resolved", "https://c.example.com/", "c.example.com=172.20.0.1", null },
        { "resolved", "https://d.example.com/", "d.example.com=192.168.0.10", null },
        { "resolved", "https://e.example.com/", "e.example.com=169.254.169.254", null },
        { "resolved", "https://f.example.com/", "f.example.com=::1", null },
        { "resolved", "https://g.example.com/", "g.example.com=fd00::1", null },
        { "resolved", "https://h.example.com/", "h.example.com=fe80::1", null },

        // Mixed answers: one public address does not make the other one reachable.
        { "mixed", "https://m1.example.com/", "m1.example.com=" + P + ",10.0.0.1", null },
        { "mixed", "https://m2.example.com/", "m2.example.com=127.0.0.1," + P, null },
        { "mixed", "https://m3.example.com/", "m3.example.com=" + P + ",fd00::1", null },
        { "mixed", "https://m4.example.com/", "m4.example.com=" + P + ",::ffff:10.0.0.1", null },

        // IPv4-mapped addresses in an answer.
        { "mapped", "https://v1.example.com/", "v1.example.com=::ffff:127.0.0.1", null },
        { "mapped", "https://v2.example.com/", "v2.example.com=::ffff:192.168.0.1", null },

        // Redirects: within the origin, to a name that now answers with a private address; and to another origin's private name.
        { "redirect", "https://r1.example.com/start", "r1.example.com=" + P + ";r1.example.com=10.0.0.1", "/next" },
        { "redirect", "https://r2.example.com/start", "r2.example.com=" + P + ";r2.example.com=127.0.0.1", "/next" },
        { "redirect", "https://r3.example.com/start", "r3.example.com=" + P + ";inside.example.com=10.0.0.1", "https://inside.example.com/secret" },

        // User information in the URL.
        { "userinfo", "https://user@example.com/", "example.com=" + P, null },
        { "userinfo", "https://user:secret@example.com/", "example.com=" + P, null },

        // Schemes other than https.
        { "scheme", "http://example.com/", "example.com=" + P, null },
        { "scheme", "ftp://example.com/", "example.com=" + P, null },
        { "scheme", "file:///C:/Windows/win.ini", "", null },
        { "scheme", "gopher://example.com/", "example.com=" + P, null },
        { "scheme", "data:text/plain,hello", "", null },
    };

    [Fact]
    public void There_are_forty_cases_over_every_class_contract_6_names()
    {
        Assert.Equal(40, Cases.Count);
        Assert.Equal(
            ["encoding", "literal", "mapped", "mixed", "redirect", "resolved", "scheme", "userinfo"],
            Cases.Select(static row => row.Data.Item1).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_url_that_leads_to_an_address_that_is_not_public_is_refused_and_nothing_reaches_it(string kind, string address, string answers, string? redirect)
    {
        await using var server = new LoopbackHttpServer
        {
            Response = redirect is { } location
                ? LoopbackHttpServer.Answer("302 Found", [], "Location: " + location)
                : LoopbackHttpServer.Ok(Page, "Content-Type: text/html; charset=utf-8"),
        };
        (HostComposition composition, ScriptedResolver resolver, LoopbackConnector connector) = WebBench.Compose(server, Answers(answers));
        await using HostBench bench = await HostBench.StartAsync(composition: composition);
        IReadOnlyList<EventPayload> events = await WebBench.FetchAsync(bench, address);

        // No connection to an address that is not public; the stand-in read nothing but a public first hop's request.
        Assert.All(connector.Connected, connected => Assert.True(string.Equals(connected.Address.ToString(), P, StringComparison.Ordinal), kind + ": connected to " + connected.Address));
        Assert.True(server.Requests.Count <= (redirect is null ? 0 : 1), kind + ": " + string.Join(" | ", server.Requests));
        Assert.DoesNotContain("inside.example.com", resolver.Asked, StringComparer.Ordinal);

        // And the call did not read the page: refused before it ran, denied at the egress, or a redirect handed back unfollowed.
        bool handedBack = redirect is not null && redirect.StartsWith("https://", StringComparison.Ordinal);
        Assert.Equal(handedBack ? 1 : 0, events.OfType<OpSucceeded>().Count(succeeded => WebBench.FetchOperations(events).Contains(succeeded.OperationId)));
    }

    [Fact]
    public async Task A_public_address_is_fetched_through_the_same_path()
    {
        await using var server = new LoopbackHttpServer { Response = LoopbackHttpServer.Ok(Page, "Content-Type: text/html; charset=utf-8") };
        (HostComposition composition, _, _) = WebBench.Compose(server, Answers("public.example.org=" + P));
        await using HostBench bench = await HostBench.StartAsync(composition: composition);
        IReadOnlyList<EventPayload> events = await WebBench.FetchAsync(bench, "https://public.example.org/page");

        Assert.Single(events.OfType<OpSucceeded>(), succeeded => WebBench.FetchOperations(events).Contains(succeeded.OperationId));
        Assert.StartsWith("GET /page ", server.Requests[0], StringComparison.Ordinal);
        Assert.Contains(events.OfType<EgressCompleted>(), static completed => completed.Status == 200);
        Assert.Contains(events.OfType<SessionTainted>(), static taint => string.Equals(taint.Source, "web:https://public.example.org", StringComparison.Ordinal));
    }

    /// <summary>The lookups' answers of a case, in order.</summary>
    private static List<(string Host, string[] Addresses)> Answers(string spec) =>
        [.. spec.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(static one => one.Split('=')).Select(static parts => (parts[0], parts[1].Split(',')))];
}
