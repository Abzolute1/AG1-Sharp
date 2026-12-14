using Ag1.Domain.Authority;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>The <c>policy</c> projection (journal schema 3): the one policy's mode and revision.</summary>
/// <param name="Mode">The mode.</param>
/// <param name="Revision">The revision of the mode and the rules together.</param>
/// <param name="LastSeq">The sequence number of the last policy event.</param>
/// <param name="HelloRequired">Whether Windows Hello is required (schema 8, C36).</param>
public sealed record PolicyRow(SessionMode Mode, PolicyRevision Revision, Seq LastSeq, bool HelloRequired = false);
