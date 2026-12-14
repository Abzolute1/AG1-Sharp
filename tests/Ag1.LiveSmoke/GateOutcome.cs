namespace Ag1.LiveSmoke;

/// <summary>How a run of the gate ended.</summary>
/// <param name="ExitCode">The exit code (<see cref="SmokeGate.Passed"/> and the others).</param>
/// <param name="Results">Each scenario's result, in order; empty when the gate refused to run.</param>
/// <param name="RunDirectory">The run's folder, when one was made.</param>
/// <param name="TranscriptPath">The transcript, when one was written.</param>
/// <param name="Refusal">Why the gate refused to run, when it did.</param>
internal sealed record GateOutcome(int ExitCode, IReadOnlyList<ScenarioResult> Results, string? RunDirectory, string? TranscriptPath, string? Refusal);
