using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.LiveSmoke;

/// <summary>
/// The tool calls of a session's last turns as <c>conversation.read</c> gives them (the journal holds only their digests): name,
/// arguments (cut at 4,096 characters by the Host), outcome and the Host's words on it.
/// </summary>
internal static class TurnCalls
{
    /// <summary>The calls of the last <paramref name="turns"/> turns of <paramref name="session"/>, oldest first.</summary>
    public static async Task<IReadOnlyList<ConversationCallBody>> ReadAsync(GateClient client, SessionId session, int turns, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ConversationBody conversation = await client.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session, turns), cancellationToken).ConfigureAwait(false);
        return [.. conversation.Turns.SelectMany(static turn => turn.Answers).SelectMany(static answer => answer.Calls ?? [])];
    }

    /// <summary>One call as a line of evidence.</summary>
    public static string Line(ConversationCallBody call)
    {
        ArgumentNullException.ThrowIfNull(call);
        return call.Name + " " + Scenarios.Cut(call.Arguments) + " -> " + call.Outcome + (call.Detail is { } detail ? ": " + Scenarios.Cut(detail) : string.Empty);
    }
}
