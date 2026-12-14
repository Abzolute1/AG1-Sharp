using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// Reads what one step of a session gave when its row is opened (<c>conversation.result</c>, 2026-12-03): the call named exactly by its
/// turn, its request and its id; the pages joined into the tool's whole data; then made into the row's words and lines on the UI thread.
/// A read the Host refuses, or one cut by the connection ending, is said in the row, which reads again when it is next opened.
/// </summary>
internal sealed class CallResults(HostConnection connection, IUiDispatcher ui, SessionId sessionId)
{
    /// <summary>The most pages joined for one step: what a tool keeps is far less, so more says something is wrong.</summary>
    public const int MostPages = 16;

    /// <summary>The sites of the conversation's web steps and their icons (2026-12-03); none where icons are not shown.</summary>
    public SiteMarks? Sites { get; init; }

    /// <summary>The session's images, read from the Host (images of 2026-12-04).</summary>
    public ImageReader Images { get; } = new(connection, sessionId);

    /// <summary>Reads the result of <paramref name="row"/>'s call and shows it there.</summary>
    public async Task ReadAsync(WorkRow row, WorkRow.CallKey call)
    {
        WorkResult? result;
        string? problem = null;
        try
        {
            result = await ReadAsync(call).ConfigureAwait(false);
        }
        catch (HostCallException refused)
        {
            (result, problem) = (null, HostRefusals.Words(refused, "What this step gave could not be read."));
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException or OperationCanceledException)
        {
            (result, problem) = (null, "The connection to the background service ended before this step's result arrived.");
        }

        ui.Post(() =>
        {
            if (result is not null)
            {
                row.Took(call, result);
            }
            else
            {
                row.Missed(call, problem ?? "What this step gave could not be read.");
            }
        });
    }

    /// <summary>
    /// The owner's Show on a mockup's card (2026-12-10): the session's board of mockups in the pane, at that version; set by the shell for
    /// the session open, and absent where there is no pane.
    /// </summary>
    /// <remarks>It answers what the owner must still be told of a Show that failed, not said in the pane; null when shown or said there.</remarks>
    public Func<string, int, Task<string?>>? ShowMockup { get; set; }

    /// <summary>Reads what <paramref name="block"/>'s <c>mockup</c> call stored, its version and size, and shows it on the card.</summary>
    public async Task ReadAsync(MockupBlock block, WorkRow.CallKey call)
    {
        (string Tool, string Text)? read;
        try
        {
            read = await TextAsync(call).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            read = null;
        }

        ui.Post(() => block.Took(call, read?.Text));
    }

    private async Task<WorkResult?> ReadAsync(WorkRow.CallKey call) =>
        await TextAsync(call).ConfigureAwait(false) is { } read
            ? WorkResults.Of(read.Tool, read.Text)
            : new WorkResult(string.Empty, [], "What this step gave is too long to show here.");

    /// <summary>The whole of what the call gave, its pages joined; null when it is longer than <see cref="MostPages"/>.</summary>
    private async Task<(string Tool, string Text)?> TextAsync(WorkRow.CallKey call)
    {
        var text = new StringBuilder();
        int offset = 0;
        for (int page = 0; page < MostPages; page++)
        {
            CallResultBody body = await connection.CallAsync<CallResultReadBody, CallResultBody>(
                UiMethods.ConversationResult,
                new CallResultReadBody(sessionId, call.CallId, TurnId.Parse(call.TurnId), call.Request, offset),
                CancellationToken.None).ConfigureAwait(false);
            _ = text.Append(body.Text);
            if (body.NextOffset is not { } next || next <= offset)
            {
                return (body.Tool, text.ToString());
            }

            offset = next;
        }

        return null;
    }
}
