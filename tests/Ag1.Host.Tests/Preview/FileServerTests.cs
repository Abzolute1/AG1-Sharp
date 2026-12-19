using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Ag1.Host.Preview;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Host.Tests.Preview;

/// <summary>
/// The preview's file server (design spec P9.0, plan revision 167): the session's folder served read-only on 127.0.0.1 alone, GET
/// and HEAD only, every request carrying the server's key and naming it as its host, and no path leading outside the folder: no
/// <c>..</c> however it is written, no drive, UNC, stream, device name, link or junction, nothing under <c>.git</c> or <c>.ag1s</c>,
/// and no folder listed.
/// </summary>
public sealed class FileServerTests : IAsyncDisposable
{
    private readonly TestWorkspace _workspace = new();
    private readonly WorkspaceFileServer _server;

    public FileServerTests()
    {
        _workspace.Write("index.html", "<h1>Home</h1>");
        _workspace.Write("app.js", "console.log(1);");
        _workspace.Write("styles/site.css", "body{}");
        _workspace.Write("game/index.html", "<p>Game</p>");
        _workspace.Write("empty/readme.txt", "no index here");
        _workspace.Write(".git/config", "[core]");
        _workspace.Write(".ag1s/state", "x");
        File.WriteAllText(Path.Combine(_workspace.Outside, "secret.txt"), "outside");
        _workspace.Junction("link", _workspace.Outside);
        WorkspaceHandle? handle = _workspace.Open();
        try
        {
            _server = WorkspaceFileServer.Start(handle);
            handle = null;
        }
        finally
        {
            handle?.Dispose();
        }
    }

    private WorkspaceFileServer Server => _server;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        _workspace.Dispose();
    }

    [Fact]
    public void It_listens_on_127_0_0_1_alone_at_a_port_windows_picked()
    {
        Assert.Equal(IPAddress.Loopback, Server.Bound.Address);
        Assert.NotEqual(0, Server.Port);
        Assert.Equal($"http://127.0.0.1:{Server.Port.ToString(CultureInfo.InvariantCulture)}", Server.Origin);
    }

    [Theory]
    [InlineData("/../outside/secret.txt")]
    [InlineData("/%2e%2e/outside/secret.txt")]
    [InlineData("/%2E%2E%2Foutside%2Fsecret.txt")]
    [InlineData("/game/../../outside/secret.txt")]
    [InlineData("/game/%2e%2e/%2e%2e/outside/secret.txt")]
    [InlineData("/./index.html")]
    [InlineData("/..%5coutside%5csecret.txt")]
    [InlineData("/%5c%5c127.0.0.1%5cc$%5cWindows%5cwin.ini")]
    [InlineData("//127.0.0.1/c$/Windows/win.ini")]
    [InlineData("/C:/Windows/win.ini")]
    [InlineData("/C%3a/Windows/win.ini")]
    [InlineData("/C:%5cWindows%5cwin.ini")]
    [InlineData("/index.html:secret")]
    [InlineData("/index.html::$DATA")]
    [InlineData("/index.html%3a%3a$DATA")]
    [InlineData("/CON")]
    [InlineData("/nul.txt")]
    [InlineData("/game/aux.html")]
    [InlineData("/COM1")]
    [InlineData("/link/secret.txt")]
    [InlineData("/link")]
    [InlineData("/.git/config")]
    [InlineData("/.GIT/config")]
    [InlineData("/.ag1s/state")]
    [InlineData("/index.html%00.js")]
    [InlineData("/%ff.html")]
    [InlineData("/%2")]
    [InlineData("/index.html.")]
    [InlineData("/index.html%20")]
    [InlineData("/INDEX~1.HTM")]
    [InlineData("index.html")]
    [InlineData("http://127.0.0.1/index.html")]
    public void No_path_reaches_outside_the_folder_or_into_its_hidden_parts(string target)
    {
        using var reply = new Disposing(Server.Answer(Head("GET", target)));

        Assert.Equal(404, reply.Value.Code);
        Assert.Null(reply.Value.File);
    }

    [Fact]
    public void A_folder_is_never_listed_it_is_sent_to_its_own_address_and_then_to_its_index_or_nothing()
    {
        FileReply folder = Server.Answer(Head("GET", "/game"));
        using var index = new Disposing(Server.Answer(Head("GET", "/game/")));
        FileReply empty = Server.Answer(Head("GET", "/empty/"));
        using var root = new Disposing(Server.Answer(Head("GET", "/")));

        Assert.Equal(301, folder.Code);
        Assert.Equal("/game/", folder.Location);
        Assert.Equal(200, index.Value.Code);
        Assert.Equal(404, empty.Code);
        Assert.Equal(200, root.Value.Code);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("OPTIONS")]
    [InlineData("PATCH")]
    [InlineData("CONNECT")]
    [InlineData("TRACE")]
    [InlineData("get")]
    public void Only_get_and_head_are_answered(string method) =>
        Assert.Equal(405, Server.Answer(Head(method, "/index.html")).Code);

    [Fact]
    public void A_request_without_the_key_or_naming_another_host_is_refused()
    {
        string port = Server.Port.ToString(CultureInfo.InvariantCulture);

        Assert.Equal(403, Server.Answer($"GET /index.html HTTP/1.1\r\nHost: 127.0.0.1:{port}").Code);
        // The key with its last digit changed: a key that already ends in 0 gets a 1, so the key sent is never the right one.
        Assert.Equal(403, Server.Answer(Head("GET", "/index.html", key: Server.Key[..^1] + (Server.Key[^1] == '0' ? "1" : "0"))).Code);
        Assert.Equal(403, Server.Answer(Head("GET", "/index.html", key: string.Empty)).Code);
        Assert.Equal(403, Server.Answer(Head("GET", "/index.html", host: $"localhost:{port}")).Code);
        Assert.Equal(403, Server.Answer(Head("GET", "/index.html", host: "127.0.0.1")).Code);
        Assert.Equal(403, Server.Answer(Head("GET", "/index.html", host: "attacker.example")).Code);
        Assert.Equal(403, Server.Answer(Head("GET", "/index.html") + $"\r\nHost: attacker.example").Code);
        Assert.Equal(403, Server.Answer(Head("GET", "/index.html") + $"\r\n{WorkspaceFileServer.KeyHeader}: {Server.Key}").Code);
        Assert.Equal(400, Server.Answer("GET /index.html").Code);
    }

    [Theory]
    [InlineData("/index.html", "text/html; charset=utf-8")]
    [InlineData("/app.js", "text/javascript; charset=utf-8")]
    [InlineData("/styles/site.css", "text/css; charset=utf-8")]
    [InlineData("/empty/readme.txt", "text/plain; charset=utf-8")]
    [InlineData("/index.html?v=2#top", "text/html; charset=utf-8")]
    public void A_file_is_served_with_its_own_type(string target, string type)
    {
        using var reply = new Disposing(Server.Answer(Head("GET", target)));

        Assert.Equal(200, reply.Value.Code);
        Assert.Equal(type, reply.Value.Type);
    }

    [Fact]
    public async Task Over_a_socket_get_sends_the_file_and_head_its_head_alone_with_the_page_rules()
    {
        string got = await SendAsync(Head("GET", "/index.html") + "\r\n\r\n");
        string head = await SendAsync(Head("HEAD", "/index.html") + "\r\n\r\n");
        string refused = await SendAsync(Head("POST", "/index.html") + "\r\nContent-Length: 0\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 200 OK\r\n", got, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\n<h1>Home</h1>", got, StringComparison.Ordinal);
        Assert.Contains("Content-Length: 13\r\n", got, StringComparison.Ordinal);
        Assert.Contains("X-Content-Type-Options: nosniff\r\n", got, StringComparison.Ordinal);
        Assert.Contains("Cache-Control: no-store\r\n", got, StringComparison.Ordinal);
        Assert.Contains("Content-Security-Policy: default-src 'self'", got, StringComparison.Ordinal);
        Assert.Contains("object-src 'none'", got, StringComparison.Ordinal);

        // A page's own fetches and sockets stay on its server: the browser asks the Host of no WebSocket, so none may leave.
        Assert.Contains("connect-src 'self' data: blob:;", got, StringComparison.Ordinal);
        Assert.Contains("frame-src 'self';", got, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'self'", got, StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 200 OK\r\n", head, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\n", head, StringComparison.Ordinal);
        Assert.Contains("Content-Length: 13\r\n", head, StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 405 ", refused, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_the_browsers_implicit_lookup_of_a_missing_root_icon_gets_no_content()
    {
        const string icon = "/favicon.ico";
        const string marker = "\r\n" + Contracts.Ipc.PreviewMethods.DefaultIconHeader + ": 1";
        string request = Head("GET", icon) + marker;
        string missing = await SendAsync(request + "\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 204 No Content\r\n", missing, StringComparison.Ordinal);
        Assert.DoesNotContain("Content-Length:", missing, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("\r\n\r\n", missing, StringComparison.Ordinal);
        Assert.Equal(404, Server.Answer(Head("GET", icon)).Code);
        Assert.Equal(404, Server.Answer(Head("GET", "/img/favicon.ico") + marker).Code);
        Assert.Equal(404, Server.Answer(Head("GET", icon + "?v=3") + marker).Code);
        Assert.Equal(404, Server.Answer(Head("HEAD", icon) + marker).Code);
        Assert.Equal(404, Server.Answer(Head("GET", "/missing.png") + marker).Code);
        Assert.Equal(403, Server.Answer(Head("GET", icon, key: "wrong") + marker).Code);
        Assert.Equal(403, Server.Answer(Head("GET", icon, host: "other") + marker).Code);

        _workspace.Write("favicon.ico", "icon-data");
        string present = await SendAsync(request + "\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200 OK\r\n", present, StringComparison.Ordinal);
        Assert.Contains("Content-Type: image/x-icon\r\n", present, StringComparison.Ordinal);
        Assert.EndsWith("icon-data", present, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_changed_on_disk_is_served_as_it_is_now()
    {
        string before = await SendAsync(Head("GET", "/app.js") + "\r\n\r\n");
        _workspace.Write("app.js", "console.log(2);");
        string after = await SendAsync(Head("GET", "/app.js") + "\r\n\r\n");

        Assert.EndsWith("console.log(1);", before, StringComparison.Ordinal);
        Assert.EndsWith("console.log(2);", after, StringComparison.Ordinal);
    }

    private string Head(string method, string target, string? key = null, string? host = null) =>
        $"{method} {target} HTTP/1.1\r\nHost: {host ?? $"127.0.0.1:{Server.Port.ToString(CultureInfo.InvariantCulture)}"}\r\n{WorkspaceFileServer.KeyHeader}: {key ?? Server.Key}";

    private async Task<string> SendAsync(string request)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, Server.Port, Ct);
        NetworkStream stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), Ct);
        using var read = new MemoryStream();
        await stream.CopyToAsync(read, Ct);
        return Encoding.UTF8.GetString(read.ToArray());
    }

    /// <summary>Closes the file a reply holds, which a test does not write.</summary>
    private sealed class Disposing(FileReply reply) : IDisposable
    {
        public FileReply Value { get; } = reply;

        public void Dispose() => Value.File?.Dispose();
    }
}
