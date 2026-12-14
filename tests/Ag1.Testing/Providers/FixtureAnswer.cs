using System.Text;

namespace Ag1.Testing.Providers;

/// <summary>An answer of the fixture server: a status, headers, and the body in the chunks it is written in.</summary>
/// <param name="Status">The status.</param>
/// <param name="Reason">The reason phrase.</param>
/// <param name="Headers">The headers.</param>
/// <param name="Chunks">The body, chunk by chunk.</param>
public sealed record FixtureAnswer(int Status, string Reason, IReadOnlyList<KeyValuePair<string, string>> Headers, IReadOnlyList<byte[]> Chunks)
{
    /// <summary>
    /// Awaited before each chunk is written, with its index: a test that sets it moves the stream in step with what it watches
    /// (plan revision 99, C43). None by default: every chunk is written at once.
    /// </summary>
    public Func<int, CancellationToken, Task>? BeforeChunk { get; init; }

    /// <summary>A text body in one chunk.</summary>
    public static FixtureAnswer Text(int status, string body, params KeyValuePair<string, string>[] headers) =>
        new(status, status == 200 ? "OK" : "Status", headers, [Encoding.UTF8.GetBytes(body)]);

    /// <summary>An event stream, written in the chunks given.</summary>
    public static FixtureAnswer EventStream(params string[] chunks) =>
        new(200, "OK", [new("Content-Type", "text/event-stream")], [.. chunks.Select(static chunk => Encoding.UTF8.GetBytes(chunk))]);
}
