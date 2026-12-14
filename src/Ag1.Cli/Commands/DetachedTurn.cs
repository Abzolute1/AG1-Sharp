using Ag1.Cli.Hosting;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s run --detach</c> (audit 2026-12-02, P7): the command waits until the Host has started the turn, says where it runs and
/// how to follow and stop it, and ends; the turn belongs to the session and runs on in the Host.
/// </summary>
internal static class DetachedTurn
{
    /// <summary>Waits for <c>turn.started</c> of <paramref name="session"/>, or for the turn to end first, and reports it.</summary>
    public static async Task<int> WaitForStartAsync(CliContext context, HostLink link, SessionId session, Task<TurnResultBody> call, CancellationToken cancellationToken)
    {
        string stream = StreamId.ForSession(session).ToString();
        while (!call.IsCompleted)
        {
            Task<bool> arrived = link.Events.WaitToReadAsync(cancellationToken).AsTask();
            if (await Task.WhenAny(call, arrived).ConfigureAwait(false) == arrived && !await arrived.ConfigureAwait(false))
            {
                break;
            }

            while (link.Events.TryRead(out Envelope? envelope))
            {
                if (string.Equals(envelope.Method, UiMethods.JournalEvent, StringComparison.Ordinal)
                    && IpcBody.Decode<JournalEventBody>(envelope.Body) is { } stored
                    && string.Equals(stored.Stream, stream, StringComparison.Ordinal)
                    && string.Equals(stored.Type, EventTypes.TurnStarted, StringComparison.Ordinal))
                {
                    context.Terminal.Write($"started  {session}\n");
                    context.Terminal.WriteError($"ag1s: the turn keeps running in the Host. 'ag1s session list' shows how it is doing; 'ag1s session stop {session}' stops it.");
                    return ExitCodes.Success;
                }
            }
        }

        // The turn ended, or was refused, before this command saw it start.
        TurnResultBody result = await call.ConfigureAwait(false);
        context.Terminal.Write($"ended  {session}\n");
        if (result.FinalText.Length > 0)
        {
            context.Terminal.Write(Sanitizer.Clean(result.FinalText) + "\n");
        }

        return ExitCodes.For(result);
    }
}
