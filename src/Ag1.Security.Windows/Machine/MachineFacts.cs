namespace Ag1.Security.Windows.Machine;

/// <summary>What this PC has for running a model: its memory, its processor and its graphics adapters.</summary>
/// <param name="RamBytes">Its installed memory.</param>
/// <param name="RamAvailableBytes">The memory free now.</param>
/// <param name="CpuName">The processor's name; null when it could not be read.</param>
/// <param name="PhysicalCores">The processor's cores.</param>
/// <param name="LogicalCores">Its hardware threads.</param>
/// <param name="Gpus">Its hardware graphics adapters, the one with the most memory first; none when it has none.</param>
public sealed record MachineFacts(long RamBytes, long RamAvailableBytes, string? CpuName, int PhysicalCores, int LogicalCores, IReadOnlyList<GpuFacts> Gpus);
