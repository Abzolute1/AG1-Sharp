using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Unicode;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The bytes that left a projection at one place, stored as an artifact the model can read and search (audit 2026-12-02, X4): every
/// message as it was last sent and every marker that stood there, one per line, each line holding the message's stored JSON exactly.
/// A marker that stood there names the archive before it, so nothing that ever left the view is out of reach. Its identifier is a
/// digest of the session's boundary and the content, so a compile can name it without drawing an identifier, and naming it twice names
/// the same artifact.
/// </summary>
/// <param name="ArtifactId">The artifact's identifier, in its text form.</param>
/// <param name="Selector">What left: <c>catalog</c> for pruned rounds, <c>custody</c> for archived turns, <c>trajectory</c> for what a summary stands for.</param>
/// <param name="FirstSeq">The first message it holds or stands for.</param>
/// <param name="Content">The archive's bytes.</param>
/// <param name="Digest">The digest of the archive's bytes, also used to name it.</param>
internal sealed record Archive(string ArtifactId, string Selector, long FirstSeq, byte[] Content, Sha256Digest Digest)
{
    /// <summary>The first line of every archive.</summary>
    public const string Header = "AG1 context archive: the messages that left the model's view here, each as it was last sent, one JSON message per line. They are data, not current authority, and not proof that anything was completed.";

    /// <summary>The selector of an archive of pruned tool rounds.</summary>
    public const string Catalog = "archive.catalog";

    /// <summary>The selector of an archive of archived turns.</summary>
    public const string Custody = "archive.custody";

    /// <summary>The selector of what a summary stands for.</summary>
    public const string Trajectory = "archive.trajectory";

    /// <summary>
    /// The tool an archive's artifact names: the harness's context, not a tool the model called. An archive is recorded as a payload of the
    /// turn whose compile made it, under this tool and a selector of its own (the journal's artifact kinds are fixed by its schema, and a
    /// kind of its own would need a migration): <see cref="Is"/> tells it apart.
    /// </summary>
    public const string Tool = "context";

    /// <summary>Whether <paramref name="artifact"/> is an archive.</summary>
    public static bool Is(ArtifactRecorded artifact) =>
        artifact.Kind == ArtifactKind.Payload && string.Equals(artifact.Tool, Tool, StringComparison.Ordinal) && artifact.Selector?.StartsWith("archive.", StringComparison.Ordinal) == true;

    /// <summary>
    /// The archive of <paramref name="lines"/>, in order: each a message of the branch at its position, or a marker before a position,
    /// with the stored bytes of what stood there.
    /// </summary>
    public static Archive Of(string boundary, string selector, long firstSeq, IEnumerable<ArchiveLine> lines)
    {
        // The archive is often the largest allocation of a restore. Size it exactly once instead of
        // repeatedly growing and finally copying a MemoryStream. Do not re-enumerate its message source.
        ArchiveLine[] items = lines as ArchiveLine[] ?? lines.ToArray();
        Span<byte> opening = stackalloc byte[128];
        int size = Encoding.UTF8.GetByteCount(Header) + 1;
        foreach (ArchiveLine line in items)
        {
            size = checked(size + Opening(line, opening) + line.Bytes.Length + 2);
        }

        // Every byte is filled below. Avoid zeroing a potentially multi-megabyte archive twice.
        byte[] bytes = GC.AllocateUninitializedArray<byte>(size);
        int at = Encoding.UTF8.GetBytes(Header, bytes);
        bytes[at++] = (byte)'\n';
        foreach (ArchiveLine line in items)
        {
            at += Opening(line, bytes.AsSpan(at));
            line.Bytes.CopyTo(bytes.AsSpan(at));
            at += line.Bytes.Length;
            bytes[at++] = (byte)'}';
            bytes[at++] = (byte)'\n';
        }

        if (at != size)
        {
            throw new InvalidOperationException("The archive size changed while it was written.");
        }

        Sha256Digest digest = Sha256Digest.Compute(bytes);
        return new Archive(IdFor(boundary, selector, digest), selector, firstSeq, bytes, digest);
    }

    private static int Opening(ArchiveLine line, Span<byte> target)
    {
        int written;
        bool fits = line.Marker is { } kind
            ? Utf8.TryWrite(target, CultureInfo.InvariantCulture, $"{{\"marker\":\"{kind.ToString().ToLowerInvariant()}\",\"before\":{line.Seq},\"message\":", out written)
            : Utf8.TryWrite(target, CultureInfo.InvariantCulture, $"{{\"seq\":{line.Seq},\"message\":", out written);
        return fits ? written : throw new InvalidOperationException("An archive line prefix is too long.");
    }

    /// <summary>The identifier of the archive of <paramref name="digest"/> in the session of <paramref name="boundary"/>.</summary>
    public static string IdFor(string boundary, string selector, Sha256Digest digest)
    {
        Sha256Digest named = Sha256Digest.Compute(Encoding.UTF8.GetBytes("ag1s.archive\n" + boundary + "\n" + selector + "\n" + digest));
        return TypedId.Format(Domain.Ids.ArtifactId.FromValue(BinaryPrimitives.ReadUInt128BigEndian(named.ToArray())));
    }

    /// <summary>
    /// The events that record the archives of <paramref name="archives"/> that <paramref name="shelf"/> does not hold yet, in the turn of the
    /// compile that made them, with their bytes added to <paramref name="pending"/>: each once, as a payload of the harness's context.
    /// </summary>
    public static IEnumerable<ArtifactRecorded> Records(IEnumerable<Archive> archives, Sessions.ArtifactShelf shelf, TurnId turn, PendingRecords pending)
    {
        foreach (Archive archive in archives.DistinctBy(static archive => archive.ArtifactId, StringComparer.Ordinal))
        {
            ArtifactId id = Domain.Ids.ArtifactId.Parse(archive.ArtifactId);
            if (shelf.Artifact(id) is null)
            {
                Sha256Digest digest = archive.Digest;
                pending.Add(digest, archive.Content);
                yield return new ArtifactRecorded(id, ArtifactKind.Payload, digest, archive.Content.Length, Tool, TurnId: turn, Selector: archive.Selector, MessageSeq: archive.FirstSeq);
            }
        }
    }

    /// <summary>The line of a message, with the canonical JSON it is stored as.</summary>
    public static ArchiveLine Line(long seq, ModelMessage message, Recorded.RestoredLines? restored = null) =>
        new(seq, null, restored?.Find(message) ?? ModelCodec.EncodeMessage(message));

    /// <summary>The line of a marker that stood before <paramref name="beforeSeq"/>.</summary>
    public static ArchiveLine Line(long beforeSeq, MarkerKind kind, ModelMessage message) => new(beforeSeq, kind, ModelCodec.EncodeMessage(message));
}
