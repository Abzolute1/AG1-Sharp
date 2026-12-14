using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>memory_docs</c> projection: the current version of one memory document (P4.4 contract 4, schema 6).</summary>
/// <param name="ScopeKey"><c>workspace/&lt;wsp_id&gt;</c> or <c>user</c>.</param>
/// <param name="Version">The current version, from 1.</param>
/// <param name="Digest">The digest of the current document, which is the blob stored under it.</param>
/// <param name="ActiveEntries">How many of its entries are active.</param>
/// <param name="UpdatedSeq">The sequence number of the <c>memory.written</c> that made this version.</param>
public sealed record MemoryDocRow(string ScopeKey, int Version, Sha256Digest Digest, int ActiveEntries, Seq UpdatedSeq);
