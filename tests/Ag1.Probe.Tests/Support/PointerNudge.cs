using Ag1.Probe.Run;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// Gives a mouse hook something to hear: moves the pointer one pixel to the right and back again, a few times.
/// The pointer ends where it began. This is the only input the harness ever makes.
/// </summary>
internal static class PointerNudge
{
    /// <summary>How many moves one nudge makes when the system accepts them all.</summary>
    public const int Moves = 6;

    /// <summary>Makes the moves and returns how many the system accepted.</summary>
    public static int Make()
    {
        int accepted = 0;
        for (int pair = 0; pair < Moves / 2; pair++)
        {
            // A move to the right is always followed by its way back, whether or not either was accepted.
            accepted += Pointer.MoveBy(1) ? 1 : 0;
            accepted += Pointer.MoveBy(-1) ? 1 : 0;
        }

        return accepted;
    }
}
