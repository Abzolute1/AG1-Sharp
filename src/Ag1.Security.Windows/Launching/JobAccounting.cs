using System.Runtime.InteropServices;

namespace Ag1.Security.Windows.Launching;

/// <summary>What a Job Object reports about the processes it held.</summary>
/// <param name="PeakJobMemoryBytes">The most memory the job committed at once.</param>
/// <param name="TotalProcesses">How many processes the job ever contained.</param>
/// <param name="ActiveProcesses">How many are still alive.</param>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct JobAccounting(long PeakJobMemoryBytes, int TotalProcesses, int ActiveProcesses);
