using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli;

/// <summary>The exit codes of <c>ag1s</c> (design spec P3.4 contract 10).</summary>
internal static class ExitCodes
{
    public const int Success = 0;
    public const int Failure = 1;
    public const int Usage = 2;
    public const int UnsupportedSystem = 3;
    public const int BlockedOnApproval = 4;

    /// <summary>
    /// The exit code for how a turn ended. A turn in which an action was held back only because nobody could
    /// be asked is 4, whatever else happened in it: the caller needs to know that a person was needed.
    /// </summary>
    public static int For(TurnResultBody turn) =>
        turn.BlockedOnApproval ? BlockedOnApproval : turn.Outcome == TurnOutcome.EndTurn ? Success : Failure;
}
