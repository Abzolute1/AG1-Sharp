namespace Ag1.Kernel.Context.Compiler;

/// <summary>An activated compaction's summary (P4.4 contract 13; plan revision 48, C1 to C3).</summary>
/// <param name="ArtifactId">The artifact that holds it, in its text form; the summary marker's state.</param>
/// <param name="CutSeq">The last message it covers.</param>
/// <param name="Text">What it says, as the marker shows it.</param>
/// <param name="Checkpoint">Whether the harness built it from the journal's records, not the model (C9).</param>
/// <param name="PinnedSeq">
/// The user's message of the turn it ran in, which it leaves verbatim, right after its marker (audit 2026-12-02, V7); null when none.
/// </param>
/// <param name="TrajectoryId">
/// The artifact that holds what the summary stands for, every message and marker as it was last sent (audit 2026-12-02, X4), which
/// the marker names; null for a compaction of an earlier build, which named none.
/// </param>
internal sealed record CompactionSummary(string ArtifactId, long CutSeq, string Text, bool Checkpoint, long? PinnedSeq = null, string? TrajectoryId = null);
