using Ag1.Domain.Errors;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Tests.Wire;

/// <summary>
/// AC-7.01's stdio framing (P7.4 contracts 1 and 2; plan revision 104, design notes C3): one message per line, a
/// carriage return before the line's end dropped, an empty line and a cut line malformed, and a line past 1 MiB refused without
/// reading on.
/// </summary>
public sealed class McpFrameReaderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lines_are_read_one_by_one_and_the_end_between_them_is_the_end()
    {
        var reader = new McpFrameReader(new MemoryStream(McpJson.Bytes("{\"a\":1}\n{\"b\":2}\r\n")));

        Assert.Equal("{\"a\":1}"u8.ToArray(), await reader.ReadAsync(Ct));
        Assert.Equal("{\"b\":2}"u8.ToArray(), await reader.ReadAsync(Ct));
        Assert.Null(await reader.ReadAsync(Ct));
    }

    [Fact]
    public async Task A_line_arriving_a_byte_at_a_time_is_read_whole()
    {
        var reader = new McpFrameReader(new TrickleStream(McpJson.Bytes("{\"a\":1}\r\n{\"b\":2}\n")));

        Assert.Equal("{\"a\":1}"u8.ToArray(), await reader.ReadAsync(Ct));
        Assert.Equal("{\"b\":2}"u8.ToArray(), await reader.ReadAsync(Ct));
        Assert.Null(await reader.ReadAsync(Ct));
    }

    [Fact]
    public async Task Only_one_carriage_return_right_before_the_end_is_dropped()
    {
        var reader = new McpFrameReader(new MemoryStream(McpJson.Bytes("{\"a\":1}\r\r\n")));

        Assert.Equal("{\"a\":1}\r"u8.ToArray(), await reader.ReadAsync(Ct));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("{\"a\":1}\n\n")]
    public async Task An_empty_line_is_malformed(string text)
    {
        var reader = new McpFrameReader(new MemoryStream(McpJson.Bytes(text)));
        McpException refused = await Assert.ThrowsAsync<McpException>(async () =>
        {
            while (await reader.ReadAsync(Ct) is not null)
            {
            }
        });

        Assert.Equal(ErrorCodes.McpMalformed, refused.Code);
    }

    [Fact]
    public async Task A_stream_that_ends_inside_a_line_is_malformed()
    {
        var reader = new McpFrameReader(new MemoryStream(McpJson.Bytes("{\"a\":1}\n{\"b\"")));
        _ = await reader.ReadAsync(Ct);

        McpException refused = await Assert.ThrowsAsync<McpException>(async () => await reader.ReadAsync(Ct));
        Assert.Equal(ErrorCodes.McpMalformed, refused.Code);
    }

    [Fact]
    public async Task A_line_of_exactly_one_mebibyte_is_read_with_or_without_its_carriage_return()
    {
        byte[] message = McpJson.OfSize(McpLimits.MaxMessageBytes);
        var reader = new McpFrameReader(new MemoryStream([.. message, (byte)'\r', (byte)'\n', .. message, (byte)'\n']));

        Assert.Equal(message, await reader.ReadAsync(Ct));
        Assert.Equal(message, await reader.ReadAsync(Ct));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task A_line_one_byte_past_one_mebibyte_is_too_large(string end)
    {
        var reader = new McpFrameReader(new MemoryStream([.. McpJson.OfSize(McpLimits.MaxMessageBytes + 1), .. McpJson.Bytes(end)]));

        McpException refused = await Assert.ThrowsAsync<McpException>(async () => await reader.ReadAsync(Ct));
        Assert.Equal(ErrorCodes.McpMessageTooLarge, refused.Code);
    }

    [Fact]
    public async Task A_line_that_never_ends_is_refused_after_little_more_than_one_mebibyte_is_read()
    {
        var endless = new EndlessStream();
        var reader = new McpFrameReader(endless);

        McpException refused = await Assert.ThrowsAsync<McpException>(async () => await reader.ReadAsync(Ct));

        Assert.Equal(ErrorCodes.McpMessageTooLarge, refused.Code);
        Assert.InRange(endless.Handed, McpLimits.MaxMessageBytes + 1, McpLimits.MaxMessageBytes + 1 + (64 * 1024));
    }

    /// <summary>Hands out its bytes one at a time.</summary>
    private sealed class TrickleStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }

    /// <summary>A stream of the byte <c>x</c> that never ends, counting what was read from it.</summary>
    private sealed class EndlessStream : Stream
    {
        public long Handed { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            buffer.Span.Fill((byte)'x');
            Handed += buffer.Length;
            return ValueTask.FromResult(buffer.Length);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
