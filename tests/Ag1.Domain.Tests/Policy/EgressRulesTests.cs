using System.Text;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tests.Policy;

/// <summary>
/// Design spec §7.5 and §7.6, "Host-mediated egress": what a well-formed request is, where a URL goes, the
/// fixed destination rules 1 and 2, and the entries of a policy's <c>egress</c> list. None of this resolves or
/// connects; it is what is decided before anything is asked of the network.
/// </summary>
public sealed class EgressRulesTests
{
    private static readonly IReadOnlyList<KeyValuePair<string, string>> NoHeaders = [];

    [Theory]
    [InlineData("example.com")]
    [InlineData("a.b.c.example.org")]
    [InlineData("xn--bcher-kva.example")]
    [InlineData("EXAMPLE.Com")]
    [InlineData("a-b.example.com")]
    [InlineData("1.example.com")]
    [InlineData("example.arpa")]
    [InlineData("home.example")]
    public void A_fully_qualified_name_the_internet_would_know_is_public(string host) => Assert.True(EgressNames.IsPublic(host));

    [Theory]
    [InlineData("")]
    [InlineData("intranet")]
    [InlineData("localhost")]
    [InlineData("printer.local")]
    [InlineData("api.localhost")]
    [InlineData("build.internal")]
    [InlineData("a.test")]
    [InlineData("a.invalid")]
    [InlineData("a.onion")]
    [InlineData("home.arpa")]
    [InlineData("router.home.arpa")]
    [InlineData("example.com.")]
    [InlineData(".example.com")]
    [InlineData("exa mple.com")]
    [InlineData("exa_mple.com")]
    [InlineData("-a.example.com")]
    [InlineData("a-.example.com")]
    [InlineData("bücher.example")]
    [InlineData("example.123")]
    [InlineData("10.0.0.1")]
    public void A_name_of_one_label_a_local_name_or_a_malformed_one_is_not_public(string host) => Assert.False(EgressNames.IsPublic(host));

    [Fact]
    public void A_name_or_a_label_that_is_too_long_is_not_public()
    {
        string label63 = new('a', 63);
        string label64 = new('a', 64);
        string name253 = string.Join('.', Enumerable.Repeat(new string('a', 49), 5)) + ".com";

        Assert.True(EgressNames.IsPublic(label63 + ".com"));
        Assert.False(EgressNames.IsPublic(label64 + ".com"));
        Assert.Equal(253, name253.Length);
        Assert.True(EgressNames.IsPublic(name253));
        Assert.False(EgressNames.IsPublic("a" + name253));
    }

    [Theory]
    [InlineData("https://example.com/a/b?c=d#frag", "https://example.com", "/a/b?c=d")]
    [InlineData("https://EXAMPLE.com:443", "https://example.com", "/")]
    [InlineData("https://example.com:8443/x", "https://example.com:8443", "/x")]
    [InlineData("http://example.com/x", "http://example.com", "/x")]
    [InlineData("http://example.com:8080/", "http://example.com:8080", "/")]
    [InlineData("https://127.0.0.1/", "https://127.0.0.1", "/")]
    [InlineData("https://[::1]/", "https://[::1]", "/")]
    public void A_url_has_an_origin_and_what_is_sent_of_it(string text, string origin, string pathAndQuery)
    {
        Assert.True(EgressDestination.TryParse(text, out EgressDestination destination));

        Assert.Equal(origin, destination.Origin);
        Assert.Equal(pathAndQuery, destination.PathAndQuery);
        Assert.Equal(origin, EgressDestination.OriginOf(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("example.com/x")]
    [InlineData("/relative")]
    [InlineData("https://user@example.com/")]
    [InlineData("https://user:secret@example.com/")]
    [InlineData("https:///nohost")]
    [InlineData("https://example.com/\r\nHost: other")]
    public void Text_that_is_not_an_absolute_url_with_a_host_and_without_credentials_has_no_destination(string? text)
    {
        Assert.False(EgressDestination.TryParse(text, out _));
        Assert.Null(EgressDestination.OriginOf(text));
    }

    [Fact]
    public void A_url_longer_than_the_limit_has_no_destination()
    {
        string atLimit = "https://example.com/" + new string('a', EgressDestination.MaxUrlBytes - "https://example.com/".Length);

        Assert.True(EgressDestination.TryParse(atLimit, out _));
        Assert.False(EgressDestination.TryParse(atLimit + "a", out _));
    }

    [Theory]
    [InlineData("https://example.com/", null)]
    [InlineData("https://sub.example.com:443/x", null)]
    [InlineData("http://example.com/", "AG1-EGR-003")]
    [InlineData("https://example.com:8443/", "AG1-EGR-003")]
    [InlineData("ftp://example.com/", "AG1-EGR-003")]
    [InlineData("http://127.0.0.1/", "AG1-EGR-003")]
    [InlineData("https://127.0.0.1/", "AG1-EGR-004")]
    [InlineData("https://[::1]/", "AG1-EGR-004")]
    [InlineData("https://[2606:4700::1111]/", "AG1-EGR-004")]
    [InlineData("https://2130706433/", "AG1-EGR-004")]
    [InlineData("https://0x7f.1/", "AG1-EGR-004")]
    [InlineData("https://017700000001/", "AG1-EGR-004")]
    [InlineData("https://localhost/", "AG1-EGR-012")]
    [InlineData("https://intranet/", "AG1-EGR-012")]
    [InlineData("https://printer.local/", "AG1-EGR-012")]
    [InlineData("https://bücher.example/", "AG1-EGR-012")]
    public void The_fixed_rules_refuse_by_scheme_and_port_then_literal_then_name(string text, string? code)
    {
        Assert.True(EgressDestination.TryParse(text, out EgressDestination destination));

        Assert.Equal(code, destination.Refusal()?.Value);
    }

    [Theory]
    [InlineData("GET", false)]
    [InlineData("HEAD", false)]
    [InlineData("POST", true)]
    [InlineData("POST", false)]
    public void A_request_with_one_of_the_three_methods_and_settable_headers_is_well_formed(string method, bool hasBody)
    {
        KeyValuePair<string, string>[] headers = [new("Accept", "text/html"), new("accept-language", "en"), new("Content-Type", "application/json"), new("If-None-Match", "\"abc\""), new("If-Modified-Since", "Sat, 01 Jan 2000 00:00:00 GMT"), new("Range", "bytes=0-99")];

        EgressDestination destination = EgressRequestRules.Check(method, "https://example.com/x", headers, hasBody, EgressRequestRules.MaxResponseBytes);

        Assert.Equal("https://example.com", destination.Origin);
        Assert.Equal(6, EgressRequestRules.AllowedHeaders.Count);
    }

    [Theory]
    [InlineData("get")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("CONNECT")]
    [InlineData("")]
    [InlineData(null)]
    public void A_method_other_than_the_three_is_malformed(string? method) =>
        Malformed(() => EgressRequestRules.Check(method, "https://example.com/", NoHeaders, hasBody: false, 1));

    [Theory]
    [InlineData("Host", "other.example")]
    [InlineData("Authorization", "Bearer x")]
    [InlineData("Cookie", "a=b")]
    [InlineData("Proxy-Authorization", "x")]
    [InlineData("Connection", "keep-alive")]
    [InlineData("Transfer-Encoding", "chunked")]
    [InlineData("User-Agent", "mine")]
    [InlineData("X-Anything", "x")]
    [InlineData("Accept", "text/html\r\nCookie: a=b")]
    [InlineData("Accept", "café")]
    public void A_header_that_is_not_one_of_the_six_or_holds_a_character_it_may_not_is_malformed(string name, string value) =>
        Malformed(() => EgressRequestRules.Check("GET", "https://example.com/", [new(name, value)], hasBody: false, 1));

    [Fact]
    public void A_request_outside_its_limits_of_shape_is_malformed()
    {
        KeyValuePair<string, string>[] many = [.. Enumerable.Repeat(new KeyValuePair<string, string>("Accept", "a"), EgressRequestRules.MaxHeaders + 1)];
        KeyValuePair<string, string>[] atLimit = [.. many.Take(EgressRequestRules.MaxHeaders)];

        Malformed(() => EgressRequestRules.Check("GET", "https://example.com/", NoHeaders, hasBody: true, 1));
        Malformed(() => EgressRequestRules.Check("HEAD", "https://example.com/", NoHeaders, hasBody: true, 1));
        Malformed(() => EgressRequestRules.Check("GET", "https://example.com/", NoHeaders, hasBody: false, 0));
        Malformed(() => EgressRequestRules.Check("GET", "https://example.com/", NoHeaders, hasBody: false, EgressRequestRules.MaxResponseBytes + 1));
        Malformed(() => EgressRequestRules.Check("GET", "https://example.com/", many, hasBody: false, 1));
        Malformed(() => EgressRequestRules.Check("GET", "https://example.com/", [new("Accept", new string('a', EgressRequestRules.MaxHeaderValueLength + 1))], hasBody: false, 1));
        Malformed(() => EgressRequestRules.Check("GET", "not a url", NoHeaders, hasBody: false, 1));
        Malformed(() => EgressRequestRules.Check("GET", "https://user@example.com/", NoHeaders, hasBody: false, 1));
        Assert.NotNull(EgressRequestRules.Check("GET", "https://example.com/", atLimit, hasBody: false, 1));
        Assert.NotNull(EgressRequestRules.Check("GET", "https://example.com/", headers: null, hasBody: false, 1));
        Assert.Equal((1024 * 1024, 16 * 1024 * 1024, 4), (EgressRequestRules.MaxBodyBytes, EgressRequestRules.MaxResponseBytes, EgressRequestRules.MaxConcurrentPerSession));
    }

    /// <summary>A request to a scheme or a host the fixed rules refuse is still well-formed: it is recorded and then denied.</summary>
    [Theory]
    [InlineData("http://example.com/")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://localhost/")]
    public void A_request_the_fixed_rules_will_refuse_is_well_formed_all_the_same(string text) =>
        Assert.NotNull(EgressRequestRules.Check("GET", text, NoHeaders, hasBody: false, 1).Refusal());

    [Fact]
    public void An_entry_is_a_public_name_or_every_name_under_one()
    {
        EgressAllowEntry exact = EgressAllowEntry.Create("Example.COM");
        EgressAllowEntry under = EgressAllowEntry.Create("*.example.com");

        Assert.Equal(("example.com", "https://example.com"), (exact.Host, exact.Origin));
        Assert.Equal(("*.example.com", "https://*.example.com"), (under.Host, under.Origin));
        Assert.True(exact.Matches("example.com"));
        Assert.True(exact.Matches("EXAMPLE.com"));
        Assert.False(exact.Matches("a.example.com"));
        Assert.False(exact.Matches("notexample.com"));
        Assert.True(under.Matches("a.example.com"));
        Assert.True(under.Matches("a.b.example.com"));
        Assert.False(under.Matches("example.com"));
        Assert.False(under.Matches("notexample.com"));
        Assert.False(under.Matches(".example.com"[1..]));
        Assert.Equal(exact, EgressAllowEntry.FromOrigin("https://example.com"));
        Assert.Equal(under, EgressAllowEntry.FromOrigin("HTTPS://*.Example.com"));
        Assert.Equal((EgressAllowEntry.Scheme, EgressAllowEntry.Port), ("https", 443));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("intranet")]
    [InlineData("*.local")]
    [InlineData("*")]
    [InlineData("*.")]
    [InlineData("**.example.com")]
    [InlineData("a.*.example.com")]
    [InlineData("127.0.0.1")]
    [InlineData("example.com:443")]
    [InlineData("example.com/path")]
    [InlineData("")]
    public void An_entry_for_anything_else_cannot_be_made(string host)
    {
        Assert.Equal(ErrorCodes.TextMalformed, Assert.Throws<MalformedValueException>(() => EgressAllowEntry.Create(host)).Code);
        Assert.Throws<MalformedValueException>(() => EgressAllowEntry.FromOrigin("https://" + host));
    }

    [Theory]
    [InlineData("http://example.com")]
    [InlineData("example.com")]
    [InlineData("ftp://example.com")]
    public void An_origin_that_is_not_https_is_no_entry(string origin) =>
        Assert.Throws<MalformedValueException>(() => EgressAllowEntry.FromOrigin(origin));

    /// <summary>
    /// Plan revision 8: the canonical form names the egress list only when it has entries, so every policy that
    /// existed before the list keeps its revision. The canonical bytes of such a policy are written out here.
    /// </summary>
    [Fact]
    public void A_policy_without_egress_entries_has_the_revision_it_had_before_the_list_existed()
    {
        var rule = new PolicyRule("write", [new ArgumentPredicate("path", PredicateKind.Prefix, "docs/")]);

        Assert.Equal(Revision("""{"mode":"Interactive","rules":[]}"""), PolicyDocument.Default.Revision);
        Assert.Equal(
            Revision("""{"mode":"Autonomous","rules":[{"predicates":[{"argument":"path","kind":"Prefix","value":"docs/"}],"tool":"write"}]}"""),
            PolicyDocument.Create(SessionMode.Autonomous, [rule]).Revision);
        Assert.Empty(PolicyDocument.Default.Egress);
        Assert.Equal(PolicyDocument.Default.Revision, PolicyDocument.Default.WithEgress(EgressAllowEntry.Create("example.com")).WithoutEgress(EgressAllowEntry.Create("example.com")).Revision);
    }

    [Fact]
    public void The_revision_identifies_the_set_of_egress_entries_whatever_their_order()
    {
        EgressAllowEntry one = EgressAllowEntry.Create("example.com");
        EgressAllowEntry two = EgressAllowEntry.Create("*.example.org");
        PolicyDocument both = PolicyDocument.Default.WithEgress(one).WithEgress(two);

        Assert.Equal(
            Revision("""{"egress":[{"host":"*.example.org","port":443,"scheme":"https"},{"host":"example.com","port":443,"scheme":"https"}],"mode":"Interactive","rules":[]}"""),
            both.Revision);
        Assert.Equal(both.Revision, PolicyDocument.Default.WithEgress(two).WithEgress(one).Revision);
        Assert.Equal(both.Revision, both.WithEgress(one).Revision);
        Assert.Equal(["*.example.org", "example.com"], both.Egress.Select(static entry => entry.Host), StringComparer.Ordinal);
        Assert.NotEqual(PolicyDocument.Default.Revision, both.Revision);
        Assert.NotEqual(both.Revision, both.WithoutEgress(one).Revision);
        Assert.Equal(both.Revision, both.WithoutEgress(EgressAllowEntry.Create("never.example")).Revision);

        // A change of mode or of rules keeps the list.
        Assert.Equal(both.Egress, both.WithMode(SessionMode.ReadOnly).Egress);
        Assert.Equal(both.Egress, both.WithRule(new PolicyRule("shell", [])).WithoutRule(new PolicyRule("shell", [])).Egress);
        Assert.True(both.AllowsEgressTo("example.com"));
        Assert.True(both.AllowsEgressTo("api.example.org"));
        Assert.False(both.AllowsEgressTo("example.org"));
        Assert.False(PolicyDocument.Default.AllowsEgressTo("example.com"));
    }

    private static PolicyRevision Revision(string canonicalJson) => new(Sha256Digest.Compute(Encoding.UTF8.GetBytes(canonicalJson)));

    private static void Malformed(Action check)
    {
        Ag1Exception refused = Assert.Throws<Ag1Exception>(check);
        Assert.Equal(ErrorCodes.EgressRequestInvalid, refused.Code);
        Assert.Equal(ErrorClass.Validation, refused.Class);
    }
}
