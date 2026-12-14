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
    /// <summary>What an occurrence of the boundary value in content is replaced by.</summary>
    public const string Removed = "[removed]";

    /// <summary>The source of content the harness wrote itself about a call that produced no tool result.</summary>
    public const string HarnessSource = "harness";

    /// <summary>The source of a tool's result.</summary>
    public static string ToolSource(string tool) => "tool:" + tool;

    public static string Wrap(string source, OperationId? operationId, string content, string boundary)
    {
        string safe = content.Replace(boundary, Removed, StringComparison.Ordinal);
        byte[] bytes = Encoding.UTF8.GetBytes(safe);
        string digest = Convert.ToHexStringLower(Sha256Digest.Compute(bytes).ToArray());
        var text = new StringBuilder(safe.Length + 256);
        text.Append("<untrusted source=\"").Append(source).Append('"');
        if (operationId is { } op)
        {
            text.Append(" op=\"").Append(op.ToString()).Append('"');
        }

        // The digest of the envelope's own content, named so that it is not taken for a file's sha256, which write and
        // edit ask for (audit of 2026-12-02, T14). A message already recorded keeps the bytes it was written with.
        text.Append(CultureInfo.InvariantCulture, $" content-sha256=\"{digest}\" bytes=\"{bytes.Length}\" boundary=\"{boundary}\">\n");
        text.Append(safe);
        if (!safe.EndsWith('\n'))
        {
            text.Append('\n');
        }

        return text.Append("</untrusted boundary=\"").Append(boundary).Append("\">").ToString();
    }
}
