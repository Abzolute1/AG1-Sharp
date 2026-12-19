using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Sessions;

internal static class SessionImages
{
    /// <summary>
    /// Makes one owner-requested image in this chat. The mailbox serializes the draw with chat and close.
    /// Only a finished image enters the transcript. The chat model sees neither its prompt nor its pixels.
    /// </summary>
    public static Task<TurnId> CreateAsync(
        SessionMailbox mailbox,
        SessionJournal journal,
        KernelPorts ports,
        Action<CancellationTokenSource?> activate,
        string prompt,
        bool edited,
        Func<CancellationToken, Task<(ReadOnlyMemory<byte> Png, int Width, int Height)>> draw,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        return mailbox.PostAsync(async () =>
        {
            using var turn = CancellationTokenSource.CreateLinkedTokenSource(mailbox.Closing, cancellationToken);
            if (journal.Record.State != Domain.StateMachines.SessionState.Active || journal.Record.OpenTurn is not null || journal.Record.ActiveGoal is not null)
            {
                throw new Ag1Exception(ErrorCodes.SessionNotActive, "Choose an open chat with no active task to make an image.");
            }

            activate(turn);
            try
            {
                turn.Token.ThrowIfCancellationRequested();
                var image = await draw(turn.Token).ConfigureAwait(false);
                // Once the provider has returned a finished canvas, record it even if the window closes.
                TurnId id = TurnId.New(ports.Ids);
                BlobReference input = await ReceiptStore.StoreAsync(ports.Blobs, Encoding.UTF8.GetBytes(prompt)).ConfigureAwait(false);
                BlobReference result = await ReceiptStore.StoreAsync(ports.Blobs, image.Png).ConfigureAwait(false);
                await journal.AppendAsync(new SessionImageCreated(id, input.Digest, result.Digest, image.Width, image.Height, edited)).ConfigureAwait(false);
                return id;
            }
            finally
            {
                activate(null);
            }
        });
    }
}
