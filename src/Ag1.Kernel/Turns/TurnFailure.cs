using Ag1.Domain.Errors;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Turns;

/// <summary>
/// What a failed turn says and where it is told (the owner's "The turn failed." of 2026-12-13, which said nothing more): every failure
/// that ends a turn has its code and a plain sentence for the person, and the observer is told the cause, the exception with it, so the
/// Host's log has one line of it. Nothing of a prompt, a file or a tool's output is put in the sentence: an exception's type and message
/// only, the message cut.
/// </summary>
internal static class TurnFailure
{
    /// <summary>The most characters of an exception's message the sentence keeps.</summary>
    public const int MaxMessage = 500;

    /// <summary>The sentence of a defect of the harness that ended a turn: what it was, and that the session goes on.</summary>
    public static string Defect(Exception defect)
    {
        ArgumentNullException.ThrowIfNull(defect);
        return $"A fault in AG1 Sharp itself stopped this turn ({defect.GetType().Name}: {Cut(defect.Message)}). Nothing more was sent to the model; the session takes your next message.";
    }

    /// <summary>The sentence of an <see cref="Ag1Exception"/> that ended a turn: its own words, or the code's when it has none.</summary>
    public static string Said(Ag1Exception failed)
    {
        ArgumentNullException.ThrowIfNull(failed);
        return failed.Message is { Length: > 0 } message ? message : $"The turn could not go on ({failed.Code.Value}).";
    }

    /// <summary>Tells <paramref name="observer"/> that the turn failed; an observer that fails is not let end anything.</summary>
    public static void Tell(ISessionObserver? observer, SessionId session, TurnId turn, ErrorCode code, string said, Exception cause)
    {
        try
        {
            observer?.OnTurnFailed(session, turn, code, said, cause);
        }
        catch (Exception unexpected) when (!Unexpected.IsFatal(unexpected))
        {
            // The turn ends as it would have; what the observer could not do is lost, as any observer call that fails is.
        }
    }

    /// <summary><paramref name="message"/> on one line, at most <see cref="MaxMessage"/> characters.</summary>
    public static string Cut(string message)
    {
        string line = (message ?? string.Empty).ReplaceLineEndings(" ").Trim();
        return line.Length <= MaxMessage ? line : line[..MaxMessage] + "…";
    }
}
