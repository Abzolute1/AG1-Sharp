using Ag1.Domain.Errors;

namespace Ag1.Host;

/// <summary>The journal's state as <c>host.status</c> reports it (audit J1, J4).</summary>
/// <param name="State">Null while the journal writes; else a value of <see cref="Contracts.Ipc.HostJournalStates"/>.</param>
/// <param name="Code">Why it does not write; null while it writes.</param>
/// <param name="Detail">What is wrong and what to do, for a person; null while it writes.</param>
internal sealed record JournalStatus(string? State, ErrorCode? Code, string? Detail)
{
    /// <summary>The journal writes.</summary>
    public static JournalStatus Writing { get; } = new(null, null, null);
}
