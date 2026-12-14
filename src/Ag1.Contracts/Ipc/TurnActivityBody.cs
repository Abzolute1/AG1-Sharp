using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// The event <c>turn.activity</c> (D-P8-65): what the model is doing now that the text and reasoning streams do not show. Not durable;
/// a client that misses one has lost nothing, and <c>turn.retry</c> withdraws it.
/// </summary>
/// <param name="SessionId">The session.</param>
/// <param name="TurnId">The turn.</param>
/// <param name="State">One of <see cref="TurnActivityStates"/>.</param>
/// <param name="Tool">For <c>drafting</c>: the tool the model names. Text from the model; never trusted. Absent otherwise.</param>
/// <param name="Call">For <c>drafting</c>: which call of the answer it is, from 1. Absent otherwise.</param>
/// <param name="Chars">For <c>drafting</c>: how many characters of arguments the model has written so far. Absent otherwise.</param>
/// <param name="Target">
/// For <c>drafting</c>: what the call is aimed at, read from the arguments written so far (a path, a command's first line, a query),
/// at most <see cref="MaxTarget"/> characters; absent while it cannot be read whole. Text from the model; never trusted.
/// </param>
/// <param name="Processed">For <c>reading</c>: how many tokens of the prompt the server has read, those from its cache included. Absent otherwise.</param>
/// <param name="Total">For <c>reading</c>: the prompt's tokens. Absent otherwise.</param>
public sealed record TurnActivityBody(SessionId SessionId, TurnId TurnId, string State, string? Tool = null, int? Call = null, long? Chars = null, string? Target = null, int? Processed = null, int? Total = null)
{
    /// <summary>The longest target the Host sends.</summary>
    public const int MaxTarget = 512;
}
