using System.Text;
using System.Text.Json;
using Ag1.Testing;

namespace Ag1.Fuzz;

/// <summary>
/// The sources of the two corpora P8.4 contract 3 adds (design notes H13): what a stdio MCP server writes,
/// well formed and not, and the paths a model names, the hostile ones of <c>fixtures/paths/hostile.json</c> and plain ones.
/// <see cref="SeedCorpus"/> mutates them as it does every target's sources.
/// </summary>
internal static class WireAndPathSeeds
{
    /// <summary>A stdio server's output: each source one or more lines, as a server writes them or as one never should.</summary>
    private static readonly (string Name, string Text)[] Lines =
    [
        ("initialize-request", """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"ag1s","version":"0.1.0"}}}""" + "\n"),
        ("initialize-result", """{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-06-18","capabilities":{"tools":{"listChanged":true}},"serverInfo":{"name":"fixture","version":"1.0"}}}""" + "\n"),
        ("initialized", """{"jsonrpc":"2.0","method":"notifications/initialized"}""" + "\n"),
        ("tools-list", """{"jsonrpc":"2.0","id":"a-2","method":"tools/list","params":{}}""" + "\n"),
        ("tools-listed", """{"jsonrpc":"2.0","id":"a-2","result":{"tools":[{"name":"echo","description":"Returns its text.","inputSchema":{"type":"object","properties":{"text":{"type":"string"}}}},{"name":"read_notes","inputSchema":{"type":"object"}}]}}""" + "\n"),
        ("tools-call", """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"echo","arguments":{"text":"héllo 😀"}}}""" + "\n"),
        ("tools-called", """{"jsonrpc":"2.0","id":3,"result":{"content":[{"type":"text","text":"hello"}],"isError":false}}""" + "\n"),
        ("method-not-found", """{"jsonrpc":"2.0","id":9,"error":{"code":-32601,"message":"Method not found"}}""" + "\n"),
        ("error-with-data", """{"jsonrpc":"2.0","id":"x","error":{"code":-32000,"message":"Tool failed","data":{"reason":["a",1,null,true]}}}""" + "\n"),
        ("server-ping", """{"jsonrpc":"2.0","id":7,"method":"ping"}""" + "\n"),
        ("list-changed", """{"jsonrpc":"2.0","method":"notifications/tools/list_changed","params":{}}""" + "\n"),
        ("array-params", """{"jsonrpc":"2.0","method":"notifications/message","params":["level","info"]}""" + "\n"),
        ("crlf-lines", """{"jsonrpc":"2.0","method":"notifications/initialized"}""" + "\r\n" + """{"jsonrpc":"2.0","id":4,"result":{}}""" + "\r\n"),
        ("handshake", """{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-11-25","capabilities":{},"serverInfo":{"name":"s","version":"1"}}}""" + "\n" + """{"jsonrpc":"2.0","method":"notifications/initialized"}""" + "\n" + """{"jsonrpc":"2.0","id":2,"result":{"tools":[]}}""" + "\n"),
        ("empty-line", "\n" + """{"jsonrpc":"2.0","id":1,"result":{}}""" + "\n"),
        ("cut-off", """{"jsonrpc":"2.0","id":1,"result":{"content":[{"type":"text","text":"cut"""),
        ("result-and-error", """{"jsonrpc":"2.0","id":5,"result":{},"error":{"code":1,"message":"both"}}""" + "\n"),
        ("old-version", """{"jsonrpc":"1.0","id":5,"result":{}}""" + "\n"),
        ("no-id-no-method", """{"jsonrpc":"2.0","result":{}}""" + "\n"),
        ("deep", """{"jsonrpc":"2.0","id":6,"result":""" + string.Concat(Enumerable.Repeat("[", 80)) + string.Concat(Enumerable.Repeat("]", 80)) + "}\n"),
        ("duplicate-member", """{"jsonrpc":"2.0","id":1,"id":2,"result":{}}""" + "\n"),
        ("not-json", "Content-Length: 42\r\n\r\n{}\n"),
    ];

    /// <summary>Plain paths a model may name, which the validator accepts.</summary>
    private static readonly string[] PlainPaths =
    [
        "README.md", "src/Calc.cs", "src\\App\\Program.cs", ".gitignore", "docs/user guide.md", "a/b/c/d/e/f/g.txt", "x.y.z", "ünïcødé/文件.txt",
        "con.txt.bak", "COM10", "~$tmp.docx", "name with  spaces/file",
    ];

    /// <summary>The MCP wire corpus's sources.</summary>
    public static IEnumerable<FuzzSeed> McpLines() => Lines.Select(static line => new FuzzSeed("mcp-" + line.Name, Encoding.UTF8.GetBytes(line.Text)));

    /// <summary>The path corpus's sources: every hostile path written out in <c>fixtures/paths/hostile.json</c>, and plain ones.</summary>
    public static IEnumerable<FuzzSeed> Paths()
    {
        using JsonDocument hostile = JsonDocument.Parse(File.ReadAllBytes(RepositoryPaths.Fixture("paths", "hostile.json")));
        FuzzSeed[] written = [.. hostile.RootElement.GetProperty("paths").EnumerateArray()
            .Where(static path => path.TryGetProperty("path", out _))
            .Select(static path => new FuzzSeed("hostile-" + path.GetProperty("id").GetString(), Encoding.UTF8.GetBytes(path.GetProperty("path").GetString()!)))];
        return [.. written, .. PlainPaths.Select(static (path, index) => new FuzzSeed("plain-" + index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture), Encoding.UTF8.GetBytes(path)))];
    }
}
