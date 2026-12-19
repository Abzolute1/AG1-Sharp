using System.Globalization;
using System.Text;
using Ag1.Contracts.Model;

namespace Ag1.Kernel.Tests.Support;

/// <summary>Every byte of a model request, part by part, for comparing two requests exactly.</summary>
internal static class RequestBytes
{
    /// <summary>The system prompt, the tool definitions, each message in order, the request's settings, and its project instructions.</summary>
    // System and tools precede the messages. Output limit/effort and instructions follow them.
    // Keep the reverse mapping here so a replay never mistakes a setting for the request tail.
    public static IReadOnlyList<byte[]> Messages(IReadOnlyList<byte[]> parts) => [.. parts.Skip(2).SkipLast(2)];

    public static IReadOnlyList<byte[]> Of(ModelRequest request) =>
    [
        Encoding.UTF8.GetBytes(request.System),
        ModelCodec.EncodeTools(request.Tools),
        .. request.Messages.Select(ModelCodec.EncodeMessage),
        Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{request.MaxOutputTokens}:{request.Effort}")),
        Encoding.UTF8.GetBytes(request.Instructions ?? "(none)"),
    ];

    /// <summary>What differs between two requests, part by part; empty when they are byte-identical.</summary>
    public static IReadOnlyList<string> Differences(ModelRequest expected, ModelRequest actual)
    {
        IReadOnlyList<byte[]> one = Of(expected);
        IReadOnlyList<byte[]> other = Of(actual);
        var problems = new List<string>();
        if (one.Count != other.Count)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"{other.Count - 4} messages instead of {one.Count - 4}"));
        }

        problems.AddRange(Enumerable.Range(0, Math.Min(one.Count, other.Count))
            .Where(at => !one[at].AsSpan().SequenceEqual(other[at]))
            .Select(static at => string.Create(CultureInfo.InvariantCulture, $"part {at} differs")));
        return problems;
    }
}
