namespace Ag1.Mcp.Transport;

/// <summary>
/// How the client reaches one MCP server (P7.4 contract 2; plan revision 106, design notes C5): one message's line
/// out, the next message's bytes in.
/// </summary>
public interface IMcpTransport
{
    /// <summary>Sends one message, a line that ends in <c>\n</c>.</summary>
    ValueTask SendAsync(ReadOnlyMemory<byte> line, CancellationToken cancellationToken);

    /// <summary>The next message's bytes, without its line's end; null when the server's output ended.</summary>
    /// <exception cref="McpException">The server broke the framing.</exception>
    ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken);
}
