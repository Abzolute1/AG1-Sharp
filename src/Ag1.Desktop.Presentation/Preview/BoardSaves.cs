using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// Keeps a board's layout with the Host for the preview desk (P9.0b, plan revision 177): shortly after each gesture, once the board has said
/// nothing new for <see cref="PreviewDesk.SaveDelay"/>, or at once when the board is left; a layout already kept is not sent again.
/// </summary>
internal sealed class BoardSaves(Func<HostConnection?> connection, TimeProvider time)
{
    private long _saves;

    /// <summary>Keeps the layout once the board has said nothing new for <see cref="PreviewDesk.SaveDelay"/>; nothing without a session.</summary>
    public void Later(PreviewBoard board, string? session)
    {
        if (session is not null)
        {
            _ = LaterAsync(board, session, Interlocked.Increment(ref _saves));
        }
    }

    /// <summary>Keeps the layout now, in the place of one waiting.</summary>
    public async Task NowAsync(PreviewBoard board, string session)
    {
        _ = Interlocked.Increment(ref _saves);
        await SaveAsync(board, session).ConfigureAwait(true);
    }

    /// <summary>Keeps the layout unless a later state, or leaving, has taken its place.</summary>
    private async Task LaterAsync(PreviewBoard board, string session, long turn)
    {
        await Task.Delay(PreviewDesk.SaveDelay, time).ConfigureAwait(false);
        if (Interlocked.Read(ref _saves) == turn)
        {
            await SaveAsync(board, session).ConfigureAwait(false);
        }
    }

    /// <summary>Sends the board's layout to the Host, unless it is the one last kept; a failure is left for the next gesture.</summary>
    private async Task SaveAsync(PreviewBoard board, string session)
    {
        if (board.State is not { } state || connection() is not { } host)
        {
            return;
        }

        BoardLayoutBody layout = BoardMessages.Layout(state);
        string written = IpcBody.Encode(layout).GetRawText();
        if (string.Equals(written, board.Kept, StringComparison.Ordinal))
        {
            return;
        }

        // Counted as kept while it is on its way, so that the same layout said again before the Host answers is not sent twice.
        string? before = board.Kept;
        board.Kept = written;
        try
        {
            _ = await host.CallAsync<PreviewBoardSaveBody, EmptyBody>(PreviewMethods.BoardSave, new PreviewBoardSaveBody(SessionId.Parse(session), board.Folder, layout), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException)
        {
            // The Host refused it or went away: the next gesture tries again.
            if (string.Equals(board.Kept, written, StringComparison.Ordinal))
            {
                board.Kept = before;
            }
        }
    }
}
