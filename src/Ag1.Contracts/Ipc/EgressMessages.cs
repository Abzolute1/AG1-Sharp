using System.Text.Json.Serialization;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Contracts.Ipc;

// The bodies of the ToolHost → Host methods (design spec §7.5, revisions 7 and 8). With them a tool host
// becomes a caller on the channel: a tool in tier T3 has no socket, and asks the Host to make a request for it.

/// <summary>The method and event names of Host-mediated egress.</summary>
public static class EgressMethods
{
    /// <summary>ToolHost → Host: make one HTTPS request.</summary>
    public const string Fetch = "egress.fetch";

    /// <summary>Host → ToolHost event: a piece of the response body.</summary>
    public const string Chunk = "egress.chunk";

    /// <summary>ToolHost → Host event: stop a request. It has no answer.</summary>
    public const string Cancel = "egress.cancel";
}

/// <summary>One header, of a request or of a response.</summary>
/// <param name="Name">The header's name.</param>
/// <param name="Value">Its value.</param>
public sealed record EgressHeaderBody(string Name, string Value);

/// <summary>The body of <c>egress.fetch</c>.</summary>
/// <param name="OperationId">The operation the tool is running for.</param>
/// <param name="Method"><c>GET</c>, <c>HEAD</c> or <c>POST</c>.</param>
/// <param name="Target">The URL (member <c>url</c>), as the tool wrote it. The Host does not trust it to be one.</param>
/// <param name="Headers">The headers the tool sets; at most 32, each one of the six a tool may set.</param>
/// <param name="MaxResponseBytes">The most bytes of response body the tool will take; 1 to 16,777,216.</param>
/// <param name="Body">The request body in base64, with <c>POST</c> only; at most 1 MiB.</param>
public sealed record EgressFetchBody(
    OperationId OperationId,
    string Method,
    [property: JsonPropertyName("url")] string Target,
    IReadOnlyList<EgressHeaderBody> Headers,
    int MaxResponseBytes,
    string? Body = null);

/// <summary>The body of the response to <c>egress.fetch</c>. The response body follows as <c>egress.chunk</c> events.</summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Headers">The response's headers, without <c>Set-Cookie</c> and the hop-by-hop ones.</param>
/// <param name="Bytes">The length of the body as it is handed over, after truncation.</param>
/// <param name="Sha256">The digest of those bytes.</param>
/// <param name="Truncated">Whether the body was cut at <c>maxResponseBytes</c>.</param>
public sealed record EgressFetchResultBody(int Status, IReadOnlyList<EgressHeaderBody> Headers, long Bytes, Sha256Digest Sha256, bool Truncated);

/// <summary>The body of an <c>egress.chunk</c> event.</summary>
/// <param name="RequestId">The id of the <c>egress.fetch</c> request this belongs to.</param>
/// <param name="Seq">The chunk's number within the response, from 0.</param>
/// <param name="Data">At most 64 KiB, base64.</param>
public sealed record EgressChunkBody(ulong RequestId, long Seq, string Data);

/// <summary>The body of an <c>egress.cancel</c> event.</summary>
/// <param name="RequestId">The id of the <c>egress.fetch</c> request to stop.</param>
public sealed record EgressCancelBody(ulong RequestId);

/// <summary>Reads what the egress bodies carry in base64.</summary>
public static class EgressMessages
{
    /// <summary>The most bytes one chunk carries.</summary>
    public const int MaxChunkBytes = ToolOutputChunk.MaxBytes;

    /// <summary>The <c>egress.chunk</c> body for a piece of a response.</summary>
    public static EgressChunkBody ToChunk(ulong requestId, long seq, ReadOnlySpan<byte> data) => new(requestId, seq, Convert.ToBase64String(data));

    /// <summary>
    /// The bytes a base64 member carries; null when it is not base64. An absent member carries nothing, which is
    /// an empty array.
    /// </summary>
    public static byte[]? Decode(string? base64)
    {
        if (base64 is null)
        {
            return [];
        }

        byte[] bytes = new byte[(base64.Length / 4 * 3) + 3];
        return Convert.TryFromBase64String(base64, bytes, out int written) ? bytes[..written] : null;
    }
}
