using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// One line of the reduction ledger (design spec §7.12): from now on the message at <paramref name="Seq"/>
/// is projected at <paramref name="Rung"/>. Entries are only ever added, and only with a higher rung than the
/// message had (CV-6); because the ledger is durable, a restart compiles the same projection (CV-5).
/// </summary>
/// <param name="Seq">The message.</param>
/// <param name="Rung">The rung it is at from now on.</param>
internal sealed record LedgerEntry(long Seq, Rung Rung);
