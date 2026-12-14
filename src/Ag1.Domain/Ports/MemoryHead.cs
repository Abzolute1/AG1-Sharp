using Ag1.Domain.Primitives;

namespace Ag1.Domain.Ports;

/// <summary>Where a memory document stands: its version and the digest of the stored document (P4.4 contract 4).</summary>
/// <param name="Version">The version, counted from 1.</param>
/// <param name="Digest">The digest of the canonical document, under which it is stored.</param>
public sealed record MemoryHead(int Version, Sha256Digest Digest);
