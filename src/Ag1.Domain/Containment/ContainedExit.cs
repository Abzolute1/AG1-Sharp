namespace Ag1.Domain.Containment;

/// <summary>How a contained process tree ended, with the job's accounting (design spec §7.8 step 8).</summary>
/// <param name="ExitCode">The exit code of the root process. Meaningless when <paramref name="TimedOut"/> is true.</param>
/// <param name="TimedOut">Whether the job was terminated because the wall-clock limit passed or the launch was cancelled.</param>
/// <param name="PeakJobMemoryBytes">The most memory the job committed at once.</param>
/// <param name="TotalProcesses">How many processes the job ever contained.</param>
public sealed record ContainedExit(int ExitCode, bool TimedOut, long PeakJobMemoryBytes, int TotalProcesses);
