using Ag1.Mcp.Transport;

namespace Ag1.Mcp.Tests.Client;

/// <summary>
/// The stdio transport (plan revision 106, design notes C5): a line sent reaches the server's input at once,
/// even through a buffered stream, and lines from the server come one by one.
/// </summary>
public sealed class McpStdioTransportTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_line_sent_through_a_buffered_input_reaches_the_server_at_once()
    {
        using var server = new MemoryStream();
        await using var buffered = new BufferedStream(server, 4096);
        var transport = new McpStdioTransport(buffered, new MemoryStream());

        await transport.SendAsync("{\"jsonrpc\":\"2.0\",\"method\":\"ping\"}\n"u8.ToArray(), Ct);

        Assert.Equal("{\"jsonrpc\":\"2.0\",\"method\":\"ping\"}\n"u8.ToArray(), server.ToArray());
    }

    [Fact]
    public async Task Lines_from_the_server_are_received_one_by_one_until_its_output_ends()
    {
        var transport = new McpStdioTransport(new MemoryStream(), new MemoryStream("{\"a\":1}\n{\"b\":2}\n"u8.ToArray()));

        Assert.Equal("{\"a\":1}"u8.ToArray(), await transport.ReceiveAsync(Ct));
        Assert.Equal("{\"b\":2}"u8.ToArray(), await transport.ReceiveAsync(Ct));
        Assert.Null(await transport.ReceiveAsync(Ct));
    }

    [Fact]
    public void Both_streams_are_needed()
    {
        _ = Assert.Throws<ArgumentNullException>(() => new McpStdioTransport(null!, new MemoryStream()));
        _ = Assert.Throws<ArgumentNullException>(() => new McpStdioTransport(new MemoryStream(), null!));
    }
}
