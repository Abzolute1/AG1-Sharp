using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Recorded;

/// <summary>An artifact of a message.</summary>
/// <param name="Record">The artifact as it was recorded.</param>
/// <param name="Text">
/// The stored text of a result artifact, read back from the blob store; null for the other kinds, which are read when they are asked for,
/// and for a result whose text is exactly what its message's envelope holds (audit 2026-12-02, V12).
/// </param>
internal sealed record StoredArtifact(ArtifactRecorded Record, string? Text);
