using System.Net;
using System.Text;
using Ag1.Domain.Primitives;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;

namespace Ag1.Host.Tests.Egress;

/// <summary>
/// The live check's logic (design spec §7.6, "Test seam"), with the seams of the tests in the place of the real
/// resolver and connector. No test starts <c>ag1s-host --egress-check</c> itself: that is the owner's alone.
/// </summary>
public sealed class EgressCheckTests : IAsyncDisposable
{
    private readonly LoopbackHttpServer _server = new();
    private readonly ScriptedResolver _resolver = new();
    private readonly LoopbackConnector _connector;

    public EgressCheckTests() => _connector = new LoopbackConnector(_server);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task One_request_is_made_to_the_checked_address_and_reported()
    {
        byte[] page = Encoding.UTF8.GetBytes("<html>live</html>");
        _server.Response = LoopbackHttpServer.Answer("200 OK", page);
        _resolver.Answer("example.com", EgressBench.Public);

        (int exit, string report) = await CheckAsync("https://example.com/");

        Assert.Equal(0, exit);
        Assert.Equal($"status     200\naddress    {EgressBench.Public}\nbytes      {page.Length}\nsha256     {Sha256Digest.Compute(page)}\n", report);
        Assert.Equal([(IPAddress.Parse(EgressBench.Public), "example.com")], _connector.Connected);
        Assert.StartsWith("GET / HTTP/1.1\r\n", Assert.Single(_server.Requests), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not a url", "AG1-EGR-011")]
    [InlineData("http://example.com/", "AG1-EGR-003")]
    [InlineData("https://example.com:8443/", "AG1-EGR-003")]
    [InlineData("https://10.0.0.1/", "AG1-EGR-004")]
    [InlineData("https://localhost/", "AG1-EGR-012")]
    [InlineData("https://unknown.example/", "AG1-EGR-008")]
    public async Task What_the_destination_rules_refuse_is_not_resolved_further_or_sent(string target, string code)
    {
        (int exit, string report) = await CheckAsync(target);

        Assert.Equal(1, exit);
        Assert.StartsWith($"refused    {code}: ", report, StringComparison.Ordinal);
        Assert.Empty(_connector.Connected);
    }

    [Fact]
    public async Task A_name_with_one_private_address_is_refused_and_the_address_named()
    {
        _resolver.Answer("mixed.example.com", EgressBench.Public, "10.0.0.1");

        (int exit, string report) = await CheckAsync("https://mixed.example.com/");

        Assert.Equal((1, "refused    AG1-EGR-005: 10.0.0.1\n"), (exit, report));
        Assert.Empty(_connector.Connected);
    }

    [Fact]
    public async Task A_connection_that_does_not_come_about_is_reported_as_such()
    {
        _resolver.Answer("example.com", EgressBench.Public);
        _connector.Refuse = true;

        (int exit, string report) = await CheckAsync("https://example.com/");

        Assert.Equal(1, exit);
        Assert.StartsWith("refused    AG1-EGR-009: ", report, StringComparison.Ordinal);
    }

    private async Task<(int Exit, string Report)> CheckAsync(string target)
    {
        using var report = new StringWriter();
        int exit = await new EgressCheck(_resolver, _connector).RunAsync(target, report, Ct);
        return (exit, report.ToString());
    }
}
