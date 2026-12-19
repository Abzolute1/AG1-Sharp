using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>How many requests a turn may make (moved out of <see cref="TurnRunner"/> unchanged, to keep that type within its size).</summary>
internal static class RequestCap
{
    /// <summary>
    /// The most requests the turn may make, judged before each one: the cap of the options when they set one (a subagent's turns, a
    /// test's), else <see cref="KernelOptions.GoalRequestsPerTurn"/> while the session's goal is at work, so that its next turn puts the
    /// goal before the model again, and no cap for a plain turn, which runs until the model is done or the owner stops it (row D-P8-122).
    /// </summary>
    public static int For(KernelOptions options, SessionRecord record) =>
        options.MaxRequestsPerTurn ?? (GoalDriver.Carries(record.ActiveGoal) ? KernelOptions.GoalRequestsPerTurn : int.MaxValue);
}
