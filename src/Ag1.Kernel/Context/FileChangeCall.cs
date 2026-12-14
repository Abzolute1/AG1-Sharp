using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Context;

/// <summary>A tool call of the history that changes a file, kept so that an interrupted change can be looked up again.</summary>
/// <param name="Turn">The turn the call was made in.</param>
/// <param name="CallId">The model's id of the call.</param>
/// <param name="Request">The request of the turn whose answer made the call, which keys its operations with its id (audit 2026-12-02 K9).</param>
/// <param name="Call">The call, checked against its tool's schema.</param>
internal sealed record FileChangeCall(TurnId Turn, string CallId, int Request, PreparedToolCall Call);
