using System.Runtime.InteropServices;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Projection;

/// <summary>
/// The result of applying one event: applied, or recognised as a repeat of an event that is already stored
/// (design spec §7.2 rule 3), in which case nothing may be appended.
/// </summary>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct ApplyOutcome(Seq? ReplayOf)
{
    public static ApplyOutcome Applied => default;

    public static ApplyOutcome Replay(Seq original) => new(original);
}
