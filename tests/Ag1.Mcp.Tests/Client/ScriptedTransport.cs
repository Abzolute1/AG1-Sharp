using System.Text;
using System.Threading.Channels;
using Ag1.Mcp.Transport;

namespace Ag1.Mcp.Tests.Client;

/// <summary>A transport whose server is the test: lines it gives are received in order, and what the client sends is kept and announced.</summary>
internal sealed class ScriptedTransport : IMcpTransport
{
    private readonly Channel<byte[]?> _incoming = Channel.CreateUnbounded<byte[]?>();
    private readonly Channel<string> _announced = Channel.CreateUnbounded<string>();
    private readonly List<string> _sent = [];

    /// <summary>Thrown from the next receive, when set.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Every line the client sent, without its line's end.</summary>
    public IReadOnlyList<string> Sent
    {
        get
        {
            lock (_sent)
            {
                return [.. _sent];
            }
        }
    }

    /// <summary>Gives the client one line from the server.</summary>
    public void Give(string json) => _incoming.Writer.TryWrite(Encoding.UTF8.GetBytes(json));

    /// <summary>Ends the server's output.</summary>
    public void End() => _incoming.Writer.TryWrite(null);

    /// <summary>The next line the client sends, waited for.</summary>
    public async Task<string> NextSentAsync(CancellationToken cancellationToken) =>
        await _announced.Reader.ReadAsync(cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);

    public ValueTask SendAsync(ReadOnlyMemory<byte> line, CancellationToken cancellationToken)
    {
        Assert.Equal((byte)'\n', line.Span[^1]);
        string text = Encoding.UTF8.GetString(line.Span[..^1]);
        lock (_sent)
        {
            _sent.Add(text);
        }

        _announced.Writer.TryWrite(text);
        return ValueTask.CompletedTask;
    }

    public async ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken)
    {
        if (Failure is { } failure)
        {
            throw failure;
        }

        // Bounded, so that a client that waits where it should not fails the test instead of stalling it.
        return await _incoming.Reader.ReadAsync(cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
    }
}
