using Ag1.Domain.Primitives;

namespace Ag1.Domain.Mcp;

/// <summary>What one call answered (plan revision 112, design notes C11; audit 2026-12-02 T10).</summary>
/// <param name="Result">The call's result object, with its <c>content</c> array, as JSON text; <c>{}</c> for a JSON-RPC error.</param>
/// <param name="IsError">Whether the server called it an error, or answered with a JSON-RPC error.</param>
/// <param name="Response">The response's bytes as the server sent them, for the artifact.</param>
/// <param name="ErrorCode">The JSON-RPC error's code, when the server answered with one.</param>
/// <param name="ErrorMessage">The JSON-RPC error's message, the server's own words, when it answered with one; never trusted.</param>
public sealed record McpCallResponse(string Result, bool IsError, ReadOnlyMemory<byte> Response, long? ErrorCode = null, string? ErrorMessage = null)
{
    /// <summary>The SHA-256 of <see cref="Response"/>.</summary>
    public Sha256Digest ResponseSha256 => Sha256Digest.Compute(Response.Span);
}
