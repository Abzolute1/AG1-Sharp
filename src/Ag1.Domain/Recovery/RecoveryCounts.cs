using System.Runtime.InteropServices;

namespace Ag1.Domain.Recovery;

/// <summary>How many things one recovery made terminal.</summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct RecoveryCounts(
    int OperationsVoided,
    int OperationsInterrupted,
    int ApprovalsVoided,
    int TicketsVoided,
    int SessionsSuspended);
