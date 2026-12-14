using Ag1.Domain.Errors;
using Ag1.Domain.StateMachines;

namespace Ag1.Journal.Projection;

/// <summary>The domain failures a projection rule can raise. Each fails one request and leaves the journal unchanged.</summary>
internal static class Reject
{
    public static JournalException Precondition(string message) => new(ErrorCodes.PreconditionViolated, message);

    public static JournalException NotFound(string what) => new(ErrorCodes.EntityNotFound, $"{what} does not exist.");

    public static JournalException AlreadyExists(string what) => new(ErrorCodes.EntityAlreadyExists, $"{what} already exists.");

    public static JournalException InvalidPayload(string message) => new(ErrorCodes.PayloadInvalid, message);

    public static AuthorityException Authority(ErrorCode code, string message) => new(code, message);

    /// <summary>Returns the target state of a legal transition; an illegal one is <see cref="ErrorCodes.IllegalTransition"/>.</summary>
    public static TState Require<TState>(Transition<TState> transition, string description)
        where TState : struct, Enum =>
        transition.TryGetState(out TState state)
            ? state
            : throw new JournalException(ErrorCodes.IllegalTransition, $"Illegal transition: {description}.");
}
