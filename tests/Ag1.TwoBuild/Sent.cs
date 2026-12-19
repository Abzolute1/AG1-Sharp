using System.Text;
using Ag1.Contracts.Model;
using Ag1.Kernel.Tests.Support;

namespace Ag1.TwoBuild;

/// <summary>One request as it was sent: its digest and every part of it, byte for byte.</summary>
internal sealed record Sent(string Digest, IReadOnlyList<byte[]> Parts)
{
    private const string File = "sent.txt";
    private readonly IReadOnlyList<byte[]> _messages = RequestBytes.Messages(Parts);

    /// <summary>The encoded messages of the request without its tail, which is rebuilt for every request.</summary>
    public IReadOnlyList<byte[]> History => [.. _messages.SkipLast(1)];

    /// <summary>The encoded tail the request was sent with: once it is answered, recorded where it was sent (audit 2026-12-02, V1).</summary>
    public byte[] Tail => _messages[^1];

    public static void Save(string directory, IReadOnlyList<ModelRequest> requests, bool append)
    {
        var text = new StringBuilder();
        foreach (ModelRequest request in requests)
        {
            text.Append(ModelCodec.RequestDigest(request).ToString()).Append('\n');
            foreach (byte[] part in RequestBytes.Of(request))
            {
                text.Append(Convert.ToBase64String(part)).Append('\n');
            }

            text.Append('\n');
        }

        string path = Path.Combine(directory, File);
        System.IO.File.WriteAllText(path, (append ? System.IO.File.ReadAllText(path) : string.Empty) + text);
    }

    public static IReadOnlyList<Sent> Load(string directory) =>
    [
        .. System.IO.File.ReadAllText(Path.Combine(directory, File)).Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(static block => block.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            .Select(static lines => new Sent(lines[0], [.. lines.Skip(1).Select(Convert.FromBase64String)])),
    ];

    public bool SameAs(ModelRequest request)
    {
        IReadOnlyList<byte[]> parts = RequestBytes.Of(request);
        return parts.Count == Parts.Count && Enumerable.Range(0, parts.Count).All(at => parts[at].AsSpan().SequenceEqual(Parts[at]));
    }

    /// <summary>
    /// Whether this request's history is, byte for byte, the front of <paramref name="request"/>'s messages, and the tail it was sent
    /// with stands right after it, as the answer to it was written after it.
    /// </summary>
    public bool HistoryStandsIn(ModelRequest request)
    {
        IReadOnlyList<byte[]> history = History;
        return request.Messages.Count > history.Count + 1
            && Enumerable.Range(0, history.Count).All(at => ModelCodec.EncodeMessage(request.Messages[at]).AsSpan().SequenceEqual(history[at]))
            && ModelCodec.EncodeMessage(request.Messages[history.Count]).AsSpan().SequenceEqual(Tail);
    }
}
