using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Ports;
using Ag1.Domain.Tools;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Context.Recorded;

/// <summary>
/// The content of an artifact, whatever its kind: the stored bytes under the digest the artifact was recorded
/// with (design spec §7.12.5, CV-8). Reading renders nothing and extracts nothing, so an artifact reads the
/// same on every build.
/// </summary>
/// <remarks>
/// A command's output written in UTF-16, as some Windows programs write it, is read as the same text in UTF-8, the encoding every
/// reader of an artifact reads (2026-12-11): its lines, its search and its offsets are those of that text.
/// </remarks>
internal static class ArtifactContent
{
    public static async Task<byte[]> ReadAsync(IBlobStore blobs, ArtifactRecorded artifact, CancellationToken cancellationToken)
    {
        byte[] content = await ReceiptStore.ReadAsync(blobs, artifact.Sha256, cancellationToken).ConfigureAwait(false);
        if (artifact.Kind != ArtifactKind.Output)
        {
            return content;
        }

        Encoding encoding = OutputText.Of(content.AsSpan(0, Math.Min(content.Length, 4096)), out int preamble);
        return encoding.CodePage == Encoding.UTF8.CodePage
            ? content
            : Encoding.UTF8.GetBytes(encoding.GetString(content, preamble, (content.Length - preamble) & ~1));
    }
}
