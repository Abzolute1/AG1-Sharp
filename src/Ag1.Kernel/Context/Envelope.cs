using System.Globalization;
using System.Text;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Context;

/// <summary>
/// The untrusted-content envelope (design spec §7.9, SI-06). Content is placed between an opening and a
/// closing marker that both carry the session's boundary value. Every occurrence of that value inside the
/// content is replaced first, so content can never contain a closing marker; nothing else about the content is
/// changed.
/// </summary>
internal static class Envelope
{
    private const string Open = "<untrusted source=\"";
    private const string Operation = "\" op=\"";
    private const string Hash = "\" content-sha256=\"";
    private const string Bytes = "\" bytes=\"";
    private const string Boundary = "\" boundary=\"";
    private const string Body = "\">\n";
    private const string Closing = "</untrusted boundary=\"";
    private const string End = "\">";

    /// <summary>What an occurrence of the boundary value in content is replaced by.</summary>
    public const string Removed = "[removed]";

    /// <summary>The source of content the harness wrote itself about a call that produced no tool result.</summary>
    public const string HarnessSource = "harness";

    /// <summary>The source of a tool's result.</summary>
    public static string ToolSource(string tool) => "tool:" + tool;

    /// <summary>
    /// Exact UTF-16 units for a text-only result on a wire that counts units. A temporary reduction may
    /// be archived in the same pass. Its digest has fixed width, so no envelope needs writing yet.
    /// </summary>
    public static int Units(int sourceLength, OperationId? operationId, ReadOnlySpan<char> content, string boundary)
    {
        ReadOnlySpan<char> safe = content.Contains(boundary, StringComparison.Ordinal)
            ? content.ToString().Replace(boundary, Removed, StringComparison.Ordinal).AsSpan()
            : content;
        Span<char> digits = stackalloc char[10];
        Encoding.UTF8.GetByteCount(safe).TryFormat(digits, out int count, provider: CultureInfo.InvariantCulture);
        int op = operationId is null ? 0 : Operation.Length + OperationId.Prefix.Length + 1 + TypedId.HexLength;
        return Open.Length + sourceLength + op + Hash.Length + 64 + Bytes.Length + count + Boundary.Length
            + boundary.Length + Body.Length + safe.Length + (safe.EndsWith('\n') ? 0 : 1) + Closing.Length + boundary.Length + End.Length;
    }

    public static string Wrap(string source, OperationId? operationId, string content, string boundary)
    {
        string safe = content.Replace(boundary, Removed, StringComparison.Ordinal);
        byte[] bytes = Encoding.UTF8.GetBytes(safe);
        string digest = Convert.ToHexStringLower(Sha256Digest.Compute(bytes).ToArray());
        var text = new StringBuilder(safe.Length + 256);
        text.Append(Open).Append(source);
        if (operationId is { } op)
        {
            text.Append(Operation).Append(op.ToString());
        }

        // Name the content digest separately from a file's sha256, which write and edit ask for.
        text.Append(Hash).Append(digest).Append(Bytes).Append(bytes.Length.ToString(CultureInfo.InvariantCulture))
            .Append(Boundary).Append(boundary).Append(Body).Append(safe);
        if (!safe.EndsWith('\n'))
        {
            text.Append('\n');
        }

        return text.Append(Closing).Append(boundary).Append(End).ToString();
    }
}
