using System.Text;
using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Mcp;
using Ag1.Mcp.Wire;

namespace Ag1.Fuzz;

/// <summary>
/// The two fuzz targets P8.4 contract 3 adds to P5's (design notes H13): the MCP wire codec, which reads what a
/// stdio server writes, and the path validator, which every path a model names passes first. Like P5's, each takes one input of bytes,
/// keeps no state and checks properties of the result; a property that does not hold throws <see cref="FuzzFindingException"/>.
/// </summary>
public static class WireAndPathTargets
{
    /// <summary>What no component of an accepted path holds: separators, the stream colon and the wildcard and redirection characters.</summary>
    private static readonly System.Buffers.SearchValues<char> NotInAName = System.Buffers.SearchValues.Create("\\/:*?\"<>|");

    /// <summary>
    /// The MCP wire codec: the bytes as a stdio server's output, read line by line whole and again one byte at a time, must give the
    /// same lines or the same refusal; each line parsed is a request, a notification or a response, and a request or notification
    /// with object or no parameters, written again by the client's own writer, parses back to the same id, method and parameters.
    /// </summary>
    /// <exception cref="McpException">The bytes are not lines of well-formed MCP messages within contract 1's limits.</exception>
    public static async Task McpWireAsync(ReadOnlyMemory<byte> data)
    {
        (List<byte[]> whole, McpException? wholeError) = await LinesAsync(new MemoryStream(data.ToArray(), writable: false)).ConfigureAwait(false);
        (List<byte[]> bytewise, McpException? bytewiseError) = await LinesAsync(new ByteAtATimeReader(data)).ConfigureAwait(false);
        Require(whole.Count == bytewise.Count && whole.Zip(bytewise).All(static pair => pair.First.AsSpan().SequenceEqual(pair.Second)), "the lines differ when the bytes arrive one at a time");
        Require((wholeError is null) == (bytewiseError is null), "the stream is refused only when the bytes arrive one way");
        if (wholeError is not null)
        {
            throw wholeError;
        }

        foreach (byte[] line in whole)
        {
            McpMessage message = McpMessage.Parse(line);
            switch (message)
            {
                case McpRequest { Params: null or { ValueKind: JsonValueKind.Object } } request:
                    var again = (McpRequest)McpMessage.Parse(Body(McpWriter.Request(request.Id, request.Method, Raw(request.Params))));
                    Require(again.Id == request.Id && string.Equals(again.Method, request.Method, StringComparison.Ordinal) && SameParams(again.Params, request.Params), "a request does not survive the client's writer");
                    break;
                case McpNotification { Params: null or { ValueKind: JsonValueKind.Object } } notification:
                    var echoed = (McpNotification)McpMessage.Parse(Body(McpWriter.Notification(notification.Method, Raw(notification.Params))));
                    Require(string.Equals(echoed.Method, notification.Method, StringComparison.Ordinal) && SameParams(echoed.Params, notification.Params), "a notification does not survive the client's writer");
                    break;
                case McpResponse response:
                    Require((response.Result is null) != (response.Error is null), "a response holds both or neither of result and error");
                    break;
            }
        }
    }

    /// <summary>
    /// The path validator (PA-2): the bytes as UTF-8 text, a model's path. A path it accepts has 1 to 64 components, each a plain
    /// name: not empty, not <c>.</c> or <c>..</c>, no separator, colon, control or wildcard character, no trailing dot or space, at
    /// most 255 units; joined again it parses to the same components. A path it refuses says why. It never throws.
    /// </summary>
    public static Task PathsAsync(ReadOnlyMemory<byte> data)
    {
        string text = Encoding.UTF8.GetString(data.Span);
        if (!WorkspacePath.TryParse(text, out WorkspacePath? path, out PathRefusal refusal))
        {
            Require(refusal != PathRefusal.None && path is null, "a refused path does not say why");
            return Task.CompletedTask;
        }

        Require(refusal == PathRefusal.None && path.Components.Count is >= 1 and <= WorkspacePath.MaxComponents, "an accepted path has no components or too many");
        foreach (string component in path.Components)
        {
            Require(
                component.Length is >= 1 and <= WorkspacePath.MaxComponentLength
                    && component is not ("." or "..")
                    && component.AsSpan().IndexOfAny(NotInAName) < 0
                    && !component.Any(static c => c < ' ')
                    && component[^1] is not ('.' or ' '),
                "an accepted component is not a plain name: " + component);
        }

        Require(WorkspacePath.TryParse(path.ToString(), out WorkspacePath? again, out _) && again.Components.SequenceEqual(path.Components, StringComparer.Ordinal), "an accepted path, joined again, parses to other components");
        return Task.CompletedTask;
    }

    private static async Task<(List<byte[]> Lines, McpException? Error)> LinesAsync(Stream stream)
    {
        var reader = new McpFrameReader(stream);
        var lines = new List<byte[]>();
        try
        {
            while (await reader.ReadAsync(CancellationToken.None).ConfigureAwait(false) is { } line)
            {
                lines.Add(line);
            }

            return (lines, null);
        }
        catch (McpException refused)
        {
            return (lines, refused);
        }
    }

    private static byte[] Raw(JsonElement? parameters) => parameters is { } value ? Encoding.UTF8.GetBytes(value.GetRawText()) : [];

    /// <summary>A written line without its <c>\n</c>.</summary>
    private static byte[] Body(byte[] line) => line[..^1];

    private static bool SameParams(JsonElement? first, JsonElement? second) =>
        string.Equals(first?.GetRawText(), second?.GetRawText(), StringComparison.Ordinal);

    private static void Require(bool holds, string property)
    {
        if (!holds)
        {
            throw new FuzzFindingException(property);
        }
    }

    /// <summary>A stream that gives its bytes one at a time.</summary>
    private sealed class ByteAtATimeReader(ReadOnlyMemory<byte> data) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => data.Length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_position == data.Length || buffer.IsEmpty)
            {
                return 0;
            }

            buffer[0] = data.Span[_position++];
            return 1;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.FromResult(Read(buffer.Span));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Task.FromResult(Read(buffer.AsSpan(offset, count)));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
