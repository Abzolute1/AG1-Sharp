using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

// conversation.result (2026-12-03): what one tool call of a session gave, as its tool recorded it, read on demand when the owner opens its row, since
// conversation.read carries only each call's command or pattern. Read-only, and open to automation as conversation.read is.

/// <summary>
/// <c>conversation.result</c>: one tool call's result, a page at a time. A server may give the calls of several answers the same id,
/// so <paramref name="TurnId"/> and <paramref name="Request"/>, as <c>conversation.read</c> gives them, name the call exactly; without
/// them the latest call of that id is read.
/// </summary>
/// <param name="SessionId">The session.</param>
/// <param name="CallId">The model's id for the call (<c>ConversationCallBody.Id</c>).</param>
/// <param name="TurnId">The turn the call was made in; absent for the latest call of that id.</param>
/// <param name="Request">The request whose answer made the call; absent for the latest call of that id in the turn.</param>
/// <param name="Offset">The first character of the page, from 0.</param>
public sealed record CallResultReadBody(SessionId SessionId, string CallId, TurnId? TurnId = null, int? Request = null, int Offset = 0);

/// <summary>
/// The answer of <c>conversation.result</c>: a page of what the call gave, as the tool recorded it in its receipt: the tool's own data, a
/// JSON object whose members are the tool's (a command's <c>exitCode</c> and the end of its output, a search's matches, a file's numbered
/// lines and their range), bounded by what the tool keeps; the pages joined are the whole object. The Host words nothing a model reads,
/// so this is the data and not the text the model was shown. A call that gave nothing (refused, denied, not run) has an empty text and
/// says why in <paramref name="Detail"/>; a call that failed says how there too.
/// </summary>
/// <param name="SessionId">The session.</param>
/// <param name="TurnId">The turn the call was made in.</param>
/// <param name="Request">The request whose answer made it.</param>
/// <param name="CallId">The model's id for the call.</param>
/// <param name="Tool">The tool the model named.</param>
/// <param name="Outcome">One of <see cref="CallOutcomes"/>.</param>
/// <param name="Text">The page of the tool's data (JSON text): at most <see cref="CallResultLimits.PageChars"/> characters from <paramref name="Offset"/>.</param>
/// <param name="Offset">Where the page starts.</param>
/// <param name="Length">The whole result's length in characters.</param>
/// <param name="NextOffset">Where the next page starts; absent on the last page.</param>
/// <param name="Detail">A failure's message, a denial's reason, or why the call was refused; absent otherwise.</param>
/// <param name="IsError">True when the model was told the call failed; absent otherwise.</param>
public sealed record CallResultBody(
    SessionId SessionId,
    TurnId TurnId,
    int Request,
    string CallId,
    string Tool,
    string Outcome,
    string Text,
    int Offset,
    int Length,
    int? NextOffset = null,
    string? Detail = null,
    bool? IsError = null);

/// <summary>The bounds of <c>conversation.result</c>.</summary>
public static class CallResultLimits
{
    /// <summary>The most characters of one page.</summary>
    public const int PageChars = 64 * 1024;

    /// <summary>The longest call id taken, as the Kernel takes it.</summary>
    public const int MaxCallIdLength = 256;
}
