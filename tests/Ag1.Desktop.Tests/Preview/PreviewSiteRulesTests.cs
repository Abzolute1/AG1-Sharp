using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Preview;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// The refusals the pane settles itself (plan revision 168): an address written out that is not public, and anything but https, are
/// refused at once in every level, as the Host would; every name and every public address is left to the Host.
/// </summary>
public sealed class PreviewSiteRulesTests
{
    [Theory]
    [InlineData("https://192.168.1.10/pixel.png", "192.168.1.10")]
    [InlineData("http://127.0.0.1:8080/", "127.0.0.1")]
    [InlineData("https://169.254.169.254/latest/meta-data", "169.254.169.254")]
    [InlineData("https://10.0.0.5/", "10.0.0.5")]
    [InlineData("https://[::1]:8443/", "::1")]
    [InlineData("https://[fe80::1]/", "fe80::1")]
    public void An_address_written_out_that_is_not_public_is_refused_with_the_address(string location, string address) =>
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.PrivateAddress, address), PreviewSiteRules.Settled(location));

    [Theory]
    [InlineData("http://example.org/")]
    [InlineData("http://93.184.215.14/lib.js")]
    [InlineData("ws://93.184.215.14/")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("ftp://example.org/x")]
    [InlineData("not an address")]
    public void Anything_but_https_is_refused_as_not_allowed(string location) =>
        Assert.Equal(new PreviewSiteResultBody(false, PreviewReasons.NotAllowed), PreviewSiteRules.Settled(location));

    [Theory]
    [InlineData("https://93.184.215.14/lib.js")]
    [InlineData("https://cdn.example.org/lib.js")]
    [InlineData("https://cdn.test/lib.png")]
    [InlineData("https://printer.local/")]
    public void A_name_or_a_public_address_over_https_is_left_to_the_host(string location) =>
        Assert.Null(PreviewSiteRules.Settled(location));
}
