using Ag1.Contracts.Ipc;

namespace Ag1.Kernel;

/// <summary>
/// What the model is doing now that the text and reasoning streams do not show (D-P8-65), for whoever shows the session's running
/// line: a request was sent and nothing has come back yet, or the model is writing a tool call. Not durable and never journaled: an
/// observer that misses one has lost nothing, and a retry withdraws it.
/// </summary>
/// <param name="State">One of <see cref="TurnActivityStates"/>.</param>
/// <param name="Tool">For <see cref="TurnActivityStates.Drafting"/>: the tool the model names; empty otherwise.</param>
/// <param name="Call">For a draft: which call of the answer it is, from 1; 0 otherwise.</param>
/// <param name="Chars">For a draft: how many characters of arguments the model has written so far.</param>
/// <param name="Target">
/// For a draft: what it is aimed at, read from the arguments written so far (a path, a command's first line, a query), as soon as
/// it can be read whole; null while it cannot. Text from the model, never trusted.
/// </param>
/// <param name="Processed">For <see cref="TurnActivityStates.Reading"/>: the prompt tokens the server has read, those from its cache included.</param>
/// <param name="Total">For <see cref="TurnActivityStates.Reading"/>: the prompt's tokens.</param>
public sealed record TurnActivity(string State, string Tool = "", int Call = 0, long Chars = 0, string? Target = null, int Processed = 0, int Total = 0)
{
    /// <summary>A request was sent to the model and nothing of its answer has arrived yet.</summary>
    public static TurnActivity Waiting { get; } = new(TurnActivityStates.Waiting);

    /// <summary>An image tool is generating a new picture.</summary>
    public static TurnActivity CreatingImage { get; } = new(TurnActivityStates.CreatingImage);

    /// <summary>An image tool is editing an existing picture.</summary>
    public static TurnActivity EditingImage { get; } = new(TurnActivityStates.EditingImage);

    /// <summary>The model server on this PC does not answer; the request waits for it (D-P8-74).</summary>
    public static TurnActivity ServerAway { get; } = new(TurnActivityStates.ServerAway);

    /// <summary>The server on this PC has read <paramref name="processed"/> of the prompt's <paramref name="total"/> tokens (D-P8-74).</summary>
    public static TurnActivity Reading(int processed, int total) => new(TurnActivityStates.Reading, Processed: processed, Total: total);
}
