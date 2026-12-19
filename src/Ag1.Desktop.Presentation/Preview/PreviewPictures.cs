using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The preview's pictures for a model that sees (plan revision 183, row D-P8-106): a page's part in view or all of it; a board as the owner
/// sees it; one frame of a board at its own size, whatever the zoom and wherever the frame lies, drawn for a moment just beyond the view in
/// a page made larger for that moment, under a still picture of the view, so that the owner sees nothing move. The answer's text says what was captured and at what size; the Host
/// fits the picture to the limits of an image sent to a model.
/// </summary>
internal sealed class PreviewPictures(PreviewPage current)
{
    /// <summary>A picture of the page shown: the part in view, or with <c>Full</c> all of it.</summary>
    internal async Task<PreviewAnswerBody> PageShotAsync(IPreviewBrowser browser, PreviewRequestBody request, CancellationToken cancellationToken)
    {
        if (PreviewShots.Measured(await browser.DevToolsAsync(PreviewShots.Metrics, "{}", cancellationToken).ConfigureAwait(true)) is not { } page)
        {
            return PreviewDesk.Refused(request, PreviewWords.NoPicture);
        }

        double ratio = await RatioAsync(browser, cancellationToken).ConfigureAwait(true);
        (double x, double y, double width, double height) = request.Full ? (0, 0, page.ContentWidth, page.ContentHeight) : (page.X, page.Y, page.Width, page.Height);
        string what = current.Board is { } board
            ? $"A picture of the board of {board.Folder}/ as the owner sees it, {PreviewShots.Size(width, height)} CSS pixels."
            : request.Full
                ? $"A picture of the whole of {current.Name}, {PreviewShots.Size(width, height)} CSS pixels."
                : $"A picture of {current.Name} as shown in the preview, the part in view, {PreviewShots.Size(width, height)} CSS pixels.";
        return await ShotAsync(browser, request, (x, y, width, height), ratio, request.Full, what, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>A picture of one frame of the board at its own size, taken while the frame is drawn beyond the view under a still picture.</summary>
    internal async Task<PreviewAnswerBody> FrameShotAsync(IPreviewBrowser browser, PreviewBoard board, string file, PreviewRequestBody request, CancellationToken cancellationToken)
    {
        if (board.State?.Frames.FirstOrDefault(frame => frame.File.Equals(file, StringComparison.OrdinalIgnoreCase)) is not { Loaded: true })
        {
            return PreviewDesk.Refused(request, PreviewWords.FrameNotReady(file));
        }

        return await PosedAsync(
            browser,
            file,
            async (part, ratio) => await ShotAsync(browser, request, part, ratio, beyond: false, $"A picture of the frame {file} at its own size, {PreviewShots.Size(part.Width, part.Height)} CSS pixels, whatever the board's zoom.", cancellationToken).ConfigureAwait(true),
            cancellationToken).ConfigureAwait(true) ?? PreviewDesk.Refused(request, PreviewWords.FrameNotReady(file));
    }

    /// <summary>
    /// Draws <paramref name="file"/>'s frame at its own size just beyond the view, under a still picture of the view, in a page made large
    /// enough to hold it, and gives <paramref name="capture"/> where it lies; null when the frame could not be posed. The owner's board is
    /// put back whatever happens.
    /// </summary>
    internal static async Task<T?> PosedAsync<T>(IPreviewBrowser browser, string file, Func<(double X, double Y, double Width, double Height), double, Task<T?>> capture, CancellationToken cancellationToken)
        where T : class
    {
        double ratio = await RatioAsync(browser, cancellationToken).ConfigureAwait(true);
        string cover = PreviewShots.Data(await browser.DevToolsAsync(PreviewShots.Capture, PreviewShots.View, cancellationToken).ConfigureAwait(true)) is { } still
            ? "data:image/png;base64," + still
            : string.Empty;
        bool grown = false;
        try
        {
            (System.Text.Json.JsonElement? answer, _) = PreviewReads.Evaluated(await browser.EvaluateAsync(PreviewShots.Pose(file, cover), cancellationToken).ConfigureAwait(true));
            if (PreviewShots.Posed(answer) is not { } posed)
            {
                return null;
            }

            // The browser draws nothing beyond the pane's size, so the page is made large enough to hold the posed frame for the capture.
            grown = true;
            _ = await browser.DevToolsAsync(PreviewShots.Grow, PreviewShots.Room(posed.RoomWidth, posed.RoomHeight), cancellationToken).ConfigureAwait(true);
            return await capture((posed.X, posed.Y, posed.Width, posed.Height), ratio).ConfigureAwait(true);
        }
        finally
        {
            // Put back even when the capture failed or the time ran out: the owner's board is never left changed.
            try
            {
                if (grown)
                {
                    _ = await browser.DevToolsAsync(PreviewShots.Shrink, "{}", CancellationToken.None).ConfigureAwait(true);
                }
            }
            finally
            {
                _ = await browser.EvaluateAsync(PreviewShots.Unpose, CancellationToken.None).ConfigureAwait(true);
            }
        }
    }

    /// <summary>Captures the part, as a PNG, or as a JPEG when the PNG would be too large to send; the answer names what it shows.</summary>
    private async Task<PreviewAnswerBody> ShotAsync(
        IPreviewBrowser browser, PreviewRequestBody request, (double X, double Y, double Width, double Height) part, double ratio, bool beyond, string what, CancellationToken cancellationToken)
    {
        string? data = PreviewShots.Data(await browser.DevToolsAsync(PreviewShots.Capture, PreviewShots.Clip(part.X, part.Y, part.Width, part.Height, ratio, beyond), cancellationToken).ConfigureAwait(true));
        if (data is { Length: > PreviewShots.MostPngChars })
        {
            data = PreviewShots.Data(await browser.DevToolsAsync(PreviewShots.Capture, PreviewShots.Clip(part.X, part.Y, part.Width, part.Height, ratio, beyond, jpeg: true), cancellationToken).ConfigureAwait(true));
        }

        return data is { Length: > 0 and <= PreviewAnswerBody.MaxPictureChars }
            ? new PreviewAnswerBody(request.RequestId, Text: what, Origin: current.Origin, Blocked: current.TakeBlocked(), Picture: data)
            : PreviewDesk.Refused(request, PreviewWords.NoPicture);
    }

    private static async Task<double> RatioAsync(IPreviewBrowser browser, CancellationToken cancellationToken) =>
        PreviewShots.Ratio(PreviewReads.Evaluated(await browser.EvaluateAsync(PreviewShots.PixelRatio, cancellationToken).ConfigureAwait(true)).Value);
}
