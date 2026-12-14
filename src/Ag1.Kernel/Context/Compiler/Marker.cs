using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>A marker of a projection and where it stands.</summary>
/// <param name="Kind">Which marker.</param>
/// <param name="Index">The index of the slot it stands before.</param>
/// <param name="BeforeSeq">The position of the message it stands before.</param>
/// <param name="State">What it was written for; the same state is the same marker.</param>
/// <param name="Form">The marker's message.</param>
/// <param name="Archive">
/// The archive this marker names and that this compile made: the bytes that left the projection where the marker stands (audit
/// 2026-12-02, X4). Null for a marker that stood before, whose archive was recorded then, and for one that names none.
/// </param>
internal sealed record Marker(MarkerKind Kind, int Index, long BeforeSeq, string State, Projected Form, Archive? Archive = null);
