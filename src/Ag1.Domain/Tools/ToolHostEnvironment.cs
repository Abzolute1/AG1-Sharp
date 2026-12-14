using Ag1.Domain.Containment;

namespace Ag1.Domain.Tools;

/// <summary>
/// What a session can run at the moment a turn is admitted: the tiers a tool host can be started in for its
/// workspace, and the pinned interpreters. Fixed for the turn.
/// </summary>
/// <param name="Tiers">The tiers that are available.</param>
/// <param name="Interpreters">The interpreters of the <c>shell</c> tool.</param>
public sealed record ToolHostEnvironment(IReadOnlyList<ContainmentTier> Tiers, IReadOnlyList<InterpreterIdentity> Interpreters)
{
    /// <summary>The interpreter known by <paramref name="shell"/>, or null when there is none.</summary>
    public InterpreterIdentity? FindInterpreter(string shell) =>
        Interpreters.FirstOrDefault(interpreter => string.Equals(interpreter.Shell, shell, StringComparison.Ordinal));
}
