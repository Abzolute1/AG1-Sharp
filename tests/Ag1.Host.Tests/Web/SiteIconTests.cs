using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Host.Tests.Support;
using Ag1.Host.Web;
using Ag1.Tools.Data;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.Web;

/// <summary>
/// A site's icon is fetched only when a client asks for it (audit of 2026-12-03): once, from the site itself by default (its
/// favicon, then the icons its home page names), from DuckDuckGo's icon service only when the user chose it, and from nobody when the
/// user chose no icons; kept on disk for thirty days, a site without one remembered for a day; an offline Host asks nobody; and a
/// name that is not a public host is refused before anything is sent.
/// </summary>
public sealed class SiteIconTests : IDisposable
{
    private readonly string _folder = Ag1.Testing.Manifest.TestManifest.CreateFolder("ag1s-icons-");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Ag1.Testing.Manifest.TestManifest.DeleteFolder(_folder);

    [Fact]
    public async Task An_icon_is_fetched_once_from_the_site_s_own_favicon_and_then_read_from_disk_until_it_is_old()
    {
        var egress = new ScriptedEgress(static _ => (200, Png()));
        var icons = new SiteIcons(egress, _folder, _time, offline: false);

        SiteIconResultBody first = await icons.ReadAsync("Docs.Example.org", Ct);
        SiteIconResultBody again = await icons.ReadAsync("docs.example.org", Ct);
        _time.Advance(SiteIcons.Found + TimeSpan.FromMinutes(1));
        SiteIconResultBody later = await icons.ReadAsync("docs.example.org", Ct);

        Assert.Equal("docs.example.org", first.Host);
        Assert.Equal(WebIcon.Bytes, Convert.FromBase64String(first.Icon!).Length);
        Assert.Equal(first.Icon, again.Icon);
        Assert.Equal(first.Icon, later.Icon);
        Assert.Equal(["https://docs.example.org/favicon.ico", "https://docs.example.org/favicon.ico"], egress.Asked, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Without_a_favicon_the_first_icon_the_home_page_names_is_fetched_and_never_an_svg()
    {
        const string Home = """<html><head><base href="https://cdn.example.org/assets/"><link rel="icon" type="image/svg+xml" href="mark.svg"><link rel="apple-touch-icon" sizes="180x180" href="touch.png"><link rel="shortcut icon" sizes="32x32" href="/icon-32.png"></head><body>x</body></html>""";
        var egress = new ScriptedEgress(request => request.Uri.AbsoluteUri switch
        {
            "https://docs.example.org/" => (200, Encoding.UTF8.GetBytes(Home)),
            "https://cdn.example.org/icon-32.png" => (200, Png()),
            _ => (404, []),
        });

        SiteIconResultBody answer = await new SiteIcons(egress, _folder, _time, offline: false).ReadAsync("docs.example.org", Ct);

        Assert.NotNull(answer.Icon);
        Assert.Equal(["https://docs.example.org/favicon.ico", "https://docs.example.org/", "https://cdn.example.org/icon-32.png"], egress.Asked, StringComparer.Ordinal);
    }

    [Fact]
    public async Task The_icon_service_is_asked_only_when_the_user_chose_it_and_nobody_when_the_user_chose_no_icons()
    {
        var egress = new ScriptedEgress(static _ => (200, Png()));
        string source = WebIconSources.Service;
        var icons = new SiteIcons(egress, _folder, _time, offline: false, () => source);

        SiteIconResultBody fromService = await icons.ReadAsync("docs.example.org", Ct);
        source = WebIconSources.None;
        SiteIconResultBody none = await icons.ReadAsync("blog.example.net", Ct);

        Assert.NotNull(fromService.Icon);
        Assert.Null(none.Icon);
        Assert.Equal(["https://icons.duckduckgo.com/ip3/docs.example.org.ico"], egress.Asked, StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_site_without_an_icon_is_remembered_for_a_day_and_a_failure_to_reach_the_service_is_not()
    {
        int answers = 0;
        var egress = new ScriptedEgress(_ => Interlocked.Increment(ref answers) == 1 ? (404, Array.Empty<byte>()) : throw new Ag1Exception(ErrorCodes.ProviderConnectFailed, "No connection came about."));
        var icons = new SiteIcons(egress, _folder, _time, offline: false);

        SiteIconResultBody none = await icons.ReadAsync("blog.example.net", Ct);
        SiteIconResultBody remembered = await icons.ReadAsync("blog.example.net", Ct);
        _time.Advance(SiteIcons.Missing);
        SiteIconResultBody unreachable = await icons.ReadAsync("blog.example.net", Ct);
        SiteIconResultBody askedAgain = await icons.ReadAsync("blog.example.net", Ct);

        // The favicon's 404 is an answer, kept for a day; then nothing answers, which is not kept: two requests each time.
        Assert.All([none, remembered, unreachable, askedAgain], static answer => Assert.Null(answer.Icon));
        Assert.Equal(6, egress.Asked.Count);
    }

    [Fact]
    public async Task An_offline_Host_asks_nobody()
    {
        var egress = new ScriptedEgress(static _ => (200, Png()));

        SiteIconResultBody answer = await new SiteIcons(egress, _folder, _time, offline: true).ReadAsync("docs.example.org", Ct);

        Assert.Null(answer.Icon);
        Assert.Empty(egress.Asked);
    }

    [Theory]
    [InlineData("")]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("docs.example.org/path")]
    [InlineData("docs.example.org:8443")]
    [InlineData("https://docs.example.org")]
    [InlineData("printer.local")]
    public async Task A_name_that_is_not_a_public_host_is_refused_before_anything_is_sent(string host)
    {
        var egress = new ScriptedEgress(static _ => (200, Png()));

        await Assert.ThrowsAsync<MalformedValueException>(() => new SiteIcons(egress, _folder, _time, offline: false).ReadAsync(host, Ct));

        Assert.Empty(egress.Asked);
    }

    [Fact]
    public async Task A_client_asks_the_Host_for_an_icon_by_its_owner_connection_only()
    {
        await using HostBench bench = await HostBench.StartAsync(offline: true);
        TestClient owner = await bench.ConnectAsync();
        await using TestClient script = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.AutomationRole);

        SiteIconResultBody answer = await owner.CallAsync<SiteIconBody, SiteIconResultBody>(SiteIconMethods.Read, new SiteIconBody("docs.example.org"));
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => script.CallAsync<SiteIconBody, SiteIconResultBody>(SiteIconMethods.Read, new SiteIconBody("docs.example.org")));

        Assert.Equal(new SiteIconResultBody("docs.example.org"), answer);
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
    }

    /// <summary>A 16 by 16 PNG of one colour, made for the test.</summary>
    private static byte[] Png()
    {
        using var rows = new MemoryStream();
        for (int y = 0; y < 16; y++)
        {
            rows.WriteByte(0);
            for (int x = 0; x < 16; x++)
            {
                rows.Write([10, 20, 30, 255]);
            }
        }

        using var compressed = new MemoryStream();
        using (var deflate = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            deflate.Write(rows.ToArray());
        }

        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, 16);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), 16);
        (header[8], header[9]) = (8, 6);
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        foreach ((string type, byte[] data) in new[] { ("IHDR", header), ("IDAT", compressed.ToArray()), ("IEND", Array.Empty<byte>()) })
        {
            byte[] length = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            png.Write(length);
            byte[] typed = [.. Encoding.ASCII.GetBytes(type), .. data];
            png.Write(typed);
            uint crc = 0xFFFFFFFF;
            foreach (byte value in typed)
            {
                crc ^= value;
                for (int k = 0; k < 8; k++)
                {
                    crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
                }
            }

            byte[] tail = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(tail, crc ^ 0xFFFFFFFF);
            png.Write(tail);
        }

        return png.ToArray();
    }

    /// <summary>The Host's egress as test data: every address asked is recorded and answered by <c>answer</c>.</summary>
    private sealed class ScriptedEgress(Func<EgressRequest, (int Status, byte[] Body)> answer) : IEgressClient
    {
        private readonly Lock _gate = new();
        private readonly List<string> _asked = [];

        public IReadOnlyList<string> Asked
        {
            get
            {
                lock (_gate)
                {
                    return [.. _asked];
                }
            }
        }

        public Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _asked.Add(request.Uri.AbsoluteUri);
            }

            (int status, byte[] body) = answer(request);
            return Task.FromResult(new EgressResponse(status, [], new MemoryStream(body), new MemoryStream()));
        }
    }
}
