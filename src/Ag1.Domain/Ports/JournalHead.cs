using System.Runtime.InteropServices;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Ports;

/// <summary>The end of the journal as seen by one read.</summary>
/// <param name="Seq">The sequence number of the last event; <see cref="Primitives.Seq.None"/> when empty.</param>
/// <param name="Hash">The hash of the last event; zero when empty.</param>
/// <param name="Epoch">The current writer epoch.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct JournalHead(Seq Seq, Sha256Digest Hash, Epoch Epoch);
