using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>One line of an <see cref="Archive"/>: a message at its position, or a marker before a position, with its stored bytes.</summary>
/// <param name="Seq">The message's position, or the position the marker stood before.</param>
/// <param name="Marker">The marker's kind; null for a message.</param>
/// <param name="Bytes">The canonical JSON the message or the marker is stored as.</param>
internal readonly record struct ArchiveLine(long Seq, MarkerKind? Marker, byte[] Bytes);
