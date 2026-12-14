using Ag1.Contracts.Ipc;
using Ag1.Host.Mcp.Catalog;
using Ag1.Host.Tests.Mcp.Catalog.Support;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.Mcp.Catalog;

/// <summary>
/// The directory's logos (D-P8-56, the owner's "you're not using the real icons for the servers"): a record's icons read as untrusted
/// text, only https on a public name kept; looked for in order, the record's own icon (the window's scheme first, only on a host the
/// server answers for, never an SVG, JPEG or WebP), the avatar of its GitHub account, its website's icon, else none; a logo and a miss
/// kept on disk within bounds; a step that could not be reached not asked again at once; offline or with icons off, nothing asked.
/// </summary>
public sealed class CatalogIconTests : IDisposable
{
    private const string Dark = "https://tool.example.dev/logo-dark.png";
    private const string Light = "https://tool.example.dev/logo-light.png";
    private const string Avatar = CatalogIcons.Avatars + "/octo?s=64";

    private readonly TestFolder _folder = new();
    private readonly ScriptedWeb _web = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));
    private readonly List<string> _sites = [];
    private byte[]? _site;
    private string _choice = WebIconSources.Site;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_records_icons_are_kept_only_as_https_on_a_public_name_with_their_kind_side_and_scheme_checked()
    {
        string icons = """
            ,"icons":[
              {"src":"https://tool.example.dev/a.png","mimeType":"image/png","sizes":["32x32","128x128"],"theme":"dark"},
              {"src":"https://tool.example.dev/b.png","mimeType":"text/html","sizes":["any","99999x1","64x64 extra"],"theme":"neon"},
              {"src":"http://tool.example.dev/c.png"},
              {"src":"https://user:secret@tool.example.dev/d.png"},
              {"src":"https://tool.example.dev:8443/e.png"},
              {"src":"https://93.184.215.14/f.png"},
              {"src":"javascript:alert(1)"},
              {"src":"https://tool.example.dev/g .png"},
              {"src":"https://tool.example.dev/h\u0007.png"},
              {"src":"https://tool.example.dev/LONG"},
              {"src":42},
              "https://tool.example.dev/not-an-object.png"
            ]
            """.Replace("LONG", new string('x', 250), StringComparison.Ordinal);

        CatalogEntry entry = Assert.Single(RegistryPages.Read(RegistryPages.Page(null, RegistryPages.Item("io.github.octo/tool", "Tool.", server: icons + RegistryPages.Remote("https://mcp.example.dev/mcp")))));

        Assert.Equal(
            [("https://tool.example.dev/a.png", "image/png", 128, "dark"), ("https://tool.example.dev/b.png", null, 0, null)],
            entry.Icons.Select(static icon => (icon.Source.AbsoluteUri, icon.MimeType, icon.Side, icon.Theme)));
    }

    [Theory]
    [InlineData(McpCatalogThemes.Dark, Dark)]
    [InlineData(McpCatalogThemes.Light, Light)]
    public async Task The_records_own_icon_for_the_windows_scheme_comes_first(string theme, string first)
    {
        _web.Serve(first, 200, TestImages.Png());

        McpCatalogIconResultBody logo = await Icons().ReadAsync(Entry(), theme, Ct);

        Assert.Equal(("record", CatalogIcons.Side), (logo.From, logo.Size));
        Assert.Equal(CatalogIcons.Side * CatalogIcons.Side * 4, Convert.FromBase64String(logo.Icon!).Length);
        Assert.Equal([first], Asked());
        Assert.Empty(_sites);
    }

    [Fact]
    public async Task Without_a_record_icon_the_github_avatar_then_the_website_icon_then_none_and_svg_or_untrusted_hosts_are_never_asked()
    {
        _web.Serve(Dark, 404, "{}");
        _web.Serve(Light, 200, new byte[CatalogIcons.MaxBytes + 1]);

        _web.Serve(Avatar, 200, TestImages.Png(48, 48));
        McpCatalogIconResultBody avatar = await Icons().ReadAsync(Entry(), McpCatalogThemes.Dark, Ct);
        _web.Serve(Avatar, 404, "{}");
        _site = new byte[Tools.Data.WebIcon.Bytes];
        McpCatalogIconResultBody site = await Icons().ReadAsync(Entry(id: "io.github.octo/second"), McpCatalogThemes.Dark, Ct);
        _site = null;
        McpCatalogIconResultBody none = await Icons().ReadAsync(Entry(id: "io.github.octo/third"), McpCatalogThemes.Dark, Ct);

        Assert.Equal(("github", CatalogIcons.Side), (avatar.From, avatar.Size));
        Assert.Equal(("site", Tools.Data.WebIcon.Size), (site.From, site.Size));
        Assert.Equal(new McpCatalogIconResultBody("io.github.octo/third"), none);
        Assert.Equal([Dark, Light, Avatar, Dark, Light, Avatar, Dark, Light, Avatar], Asked());
        Assert.Equal(["tool.example.dev", "tool.example.dev"], _sites);
        Assert.DoesNotContain(_web.Requests, static request => request.Uri.AbsoluteUri.Contains("svg", StringComparison.Ordinal) || request.Uri.Host.EndsWith("evil.example.net", StringComparison.Ordinal));
        Assert.All(_web.Requests, static request => Assert.Equal([request.Uri.GetLeftPart(UriPartial.Authority)], request.Scope.Origins));
    }

    [Fact]
    public async Task A_logo_and_a_miss_are_kept_on_disk_and_a_miss_is_looked_for_again_only_after_a_week()
    {
        _web.Serve(Dark, 200, TestImages.Png());
        McpCatalogIconResultBody found = await Icons().ReadAsync(Entry(), McpCatalogThemes.Dark, Ct);
        McpCatalogIconResultBody kept = await Icons().ReadAsync(Entry(), McpCatalogThemes.Dark, Ct);
        int afterFound = _web.Requests.Count;
        _web.Serve(Dark, 404, "{}");

        McpCatalogIconResultBody missed = await Icons().ReadAsync(Entry(id: "io.github.octo/none"), McpCatalogThemes.Dark, Ct);
        int afterMiss = _web.Requests.Count;
        _ = await Icons().ReadAsync(Entry(id: "io.github.octo/none"), McpCatalogThemes.Dark, Ct);
        _time.Advance(CatalogIcons.Missing - TimeSpan.FromMinutes(1));
        _ = await Icons().ReadAsync(Entry(id: "io.github.octo/none"), McpCatalogThemes.Dark, Ct);
        int withinWeek = _web.Requests.Count;
        _time.Advance(TimeSpan.FromMinutes(2));
        _ = await Icons().ReadAsync(Entry(id: "io.github.octo/none"), McpCatalogThemes.Dark, Ct);

        Assert.Equal(found, kept);
        Assert.Equal(1, afterFound);
        Assert.Null(missed.Icon);
        Assert.Equal(afterMiss, withinWeek);
        Assert.True(_web.Requests.Count > withinWeek, "A week later the miss is looked for again.");
    }

    [Fact]
    public async Task A_logo_that_could_not_be_reached_is_not_asked_again_for_ten_minutes_and_not_kept()
    {
        _web.Serve(Dark, _ => throw new IOException("No route."));
        _web.Serve(Light, _ => throw new IOException("No route."));
        _web.Serve(Avatar, _ => throw new IOException("No route."));
        var icons = Icons();
        CatalogEntry entry = Entry(website: null);

        McpCatalogIconResultBody first = await icons.ReadAsync(entry, McpCatalogThemes.Dark, Ct);
        int once = _web.Requests.Count;
        _ = await icons.ReadAsync(entry, McpCatalogThemes.Dark, Ct);
        int quiet = _web.Requests.Count;
        _time.Advance(CatalogIcons.Quiet);
        _ = await icons.ReadAsync(entry, McpCatalogThemes.Dark, Ct);

        Assert.Null(first.Icon);
        Assert.Equal((3, 3), (once, quiet));
        Assert.Equal(6, _web.Requests.Count);
        Assert.Empty(Directory.Exists(Path.Combine(_folder.Path, "mcp-icons")) ? Directory.GetFiles(Path.Combine(_folder.Path, "mcp-icons")) : []);
    }

    [Fact]
    public async Task Offline_or_with_icons_turned_off_nothing_is_asked()
    {
        _web.Serve(Dark, 200, TestImages.Png());

        McpCatalogIconResultBody offline = await Icons(offline: true).ReadAsync(Entry(), McpCatalogThemes.Dark, Ct);
        _choice = WebIconSources.None;
        McpCatalogIconResultBody off = await Icons().ReadAsync(Entry(), McpCatalogThemes.Dark, Ct);

        Assert.Equal((new McpCatalogIconResultBody("io.github.octo/tool"), new McpCatalogIconResultBody("io.github.octo/tool")), (offline, off));
        Assert.Empty(_web.Requests);
        Assert.Empty(_sites);
    }

    [Fact]
    public async Task A_kept_file_that_is_not_what_was_written_is_looked_for_again()
    {
        _web.Serve(Dark, 200, TestImages.Png());
        _ = await Icons().ReadAsync(Entry(), McpCatalogThemes.Dark, Ct);
        string file = Assert.Single(Directory.GetFiles(Path.Combine(_folder.Path, "mcp-icons")));
        File.WriteAllBytes(file, [9, 64, 1, 2, 3]);
        File.SetLastWriteTimeUtc(file, _time.GetUtcNow().UtcDateTime);

        McpCatalogIconResultBody again = await Icons().ReadAsync(Entry(), McpCatalogThemes.Dark, Ct);

        Assert.Equal("record", again.From);
        Assert.Equal(2, _web.Requests.Count);
    }

    [Fact]
    public void The_folder_keeps_at_most_its_bound_letting_the_oldest_go()
    {
        string folder = Path.Combine(_folder.Path, "mcp-icons");
        Directory.CreateDirectory(folder);
        DateTime start = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int index = 0; index < CatalogIcons.MaxFiles + 5; index++)
        {
            string path = Path.Combine(folder, index.ToString("D5", System.Globalization.CultureInfo.InvariantCulture) + ".logo");
            File.WriteAllBytes(path, []);
            File.SetLastWriteTimeUtc(path, start.AddMinutes(index));
        }

        Icons().Trim();

        string[] left = [.. Directory.GetFiles(folder).Select(static file => Path.GetFileNameWithoutExtension(file)).Order(StringComparer.Ordinal)];
        Assert.Equal(CatalogIcons.MaxFiles, left.Length);
        Assert.Equal("00005", left[0]);
    }

    private CatalogIcons Icons(bool offline = false) => new(_web, _folder.Path, _time, offline, () => _choice, (host, _) =>
    {
        _sites.Add(host);
        return Task.FromResult(_site);
    });

    private string[] Asked() => [.. _web.Requests.Select(static request => request.Uri.AbsoluteUri)];

    /// <summary>A server whose record names an SVG, an icon on a host it does not answer for, and a dark and a light PNG on its own website.</summary>
    private static CatalogEntry Entry(string id = "io.github.octo/tool", string? website = "https://tool.example.dev")
    {
        string icons = ",\"icons\":["
            + "{\"src\":\"https://tool.example.dev/logo.svg\",\"mimeType\":\"image/svg+xml\",\"theme\":\"dark\"},"
            + "{\"src\":\"https://cdn.evil.example.net/logo.png\",\"mimeType\":\"image/png\",\"theme\":\"dark\"},"
            + "{\"src\":\"https://tool.example.dev/logo.jpg\",\"theme\":\"dark\"},"
            + "{\"src\":" + RegistryPages.Quote(Light) + ",\"mimeType\":\"image/png\",\"sizes\":[\"64x64\"],\"theme\":\"light\"},"
            + "{\"src\":" + RegistryPages.Quote(Dark) + ",\"mimeType\":\"image/png\",\"sizes\":[\"256x256\"],\"theme\":\"dark\"}]";
        string site = website is null ? string.Empty : ",\"websiteUrl\":" + RegistryPages.Quote(website);
        string server = icons + site + ",\"repository\":{\"url\":\"https://github.com/octo/tool\",\"source\":\"github\"}" + RegistryPages.Remote("https://mcp.example.dev/mcp");
        return Assert.Single(RegistryPages.Read(RegistryPages.Page(null, RegistryPages.Item(id, "A tool.", server: server))));
    }
}
