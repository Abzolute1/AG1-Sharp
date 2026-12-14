using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Transport;

/// <summary>
/// The stdio transport of P7.4 contract 2 (plan revision 106, design notes C5): newline-delimited JSON over the
/// server's input and output, which the caller owns. Step 1's <see cref="McpFrameReader"/> reads the output.
/// </summary>
public sealed class McpStdioTransport : IMcpTransport
{
    private readonly Stream _toServer;
    private readonly McpFrameReader _reader;

    /// <summary>Speaks to a server through <paramref name="toServer"/>, its input, and <paramref name="fromServer"/>, its output.</summary>
    public McpStdioTransport(Stream toServer, Stream fromServer)
    {
        ArgumentNullException.ThrowIfNull(toServer);
        ArgumentNullException.ThrowIfNull(fromServer);
        _toServer = toServer;
        _reader = new McpFrameReader(fromServer);
    }

    /// <inheritdoc/>
    public async ValueTask SendAsync(ReadOnlyMemory<byte> line, CancellationToken cancellationToken)
    {
        await _toServer.WriteAsync(line, cancellationToken).ConfigureAwait(false);
        await _toServer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken) => _reader.ReadAsync(cancellationToken);
}
