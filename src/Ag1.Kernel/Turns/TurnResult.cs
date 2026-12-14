using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Turns;

/// <summary>How a turn came out.</summary>
/// <param name="TurnId">The turn.</param>
/// <param name="Outcome">How it ended, as journaled.</param>
/// <param name="Requests">How many model requests it made.</param>
/// <param name="FinalText">The text of the model's last answer.</param>
/// <param name="Error">The code of the error that ended it, when it failed.</param>
/// <param name="BlockedOnApproval">Whether an action was denied only because nobody was there to ask (exit code 4 of <c>ag1s run</c>).</param>
/// <param name="ErrorMessage">
/// What the error that ended it says, when it failed (audit 2026-12-02, P3): the Host's words, and for a provider's failure the
/// provider's own, redacted and cut, with the id of the request. Shown to the person; never interpreted.
/// </param>
public sealed record TurnResult(TurnId TurnId, TurnOutcome Outcome, int Requests, string FinalText, ErrorCode? Error, bool BlockedOnApproval, string? ErrorMessage = null);
