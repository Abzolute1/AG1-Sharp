using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>Runs a preview request against the desktop browser and bounds the wait for each reply.</summary>
internal sealed class PreviewRunner(PreviewDesk desk, PreviewIdle idle, IUiDispatcher ui, TimeProvider time)
{
    private readonly PreviewPictures _pictures = new(desk.Page);

    /// <summary>
    /// Runs one action in the pane and its answer, on the UI thread, where every step goes on: the browser is called there alone. Internal for
    /// the tests, which drive a fake browser. Each action starts the idle time again (<see cref="PreviewDesk.IdleTime"/>).
    /// </summary>
    internal async Task<PreviewAnswerBody> RunAsync(PreviewRequestBody request, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool woke = desk.Browser is { } asleep && await idle.WakeAsync(asleep, request, cancellationToken).ConfigureAwait(true);
            string? back = desk.Browser is { } shown ? await desk.Tabs.RestoreAsync(shown, request, cancellationToken).ConfigureAwait(true) : null;
            PreviewAnswerBody answer = await ActAsync(request, cancellationToken).ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            desk.Tabs.Acted(request, answer);
            answer = back is null ? answer : PreviewTabs.Noted(answer, back);
            return woke ? PreviewIdle.Woken(answer) : answer;
        }
        finally
        {
            idle.Rest();
        }
    }

    private async Task<PreviewAnswerBody> ActAsync(PreviewRequestBody request, CancellationToken cancellationToken)
    {
        if (desk.Browser is not { } browser)
        {
            return PreviewDesk.Refused(request, PreviewWords.NoPane);
        }

        if (string.Equals(request.Action, PreviewActions.Mockup, StringComparison.Ordinal))
        {
            return await desk.Mockup.CallAsync(browser, request, cancellationToken).ConfigureAwait(true);
        }

        if (string.Equals(request.Action, PreviewActions.Open, StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(request.Location, UriKind.Absolute, out Uri? address) || request.Origin is not { } origin || request.Key is not { } key)
            {
                return PreviewDesk.Refused(request, PreviewWords.NoPane);
            }

            if (desk.PrepareSessionAsync is { } prepare)
            {
                await prepare(request.SessionId.ToString(), cancellationToken).ConfigureAwait(true);
            }

            await desk.LeaveBoardAsync().ConfigureAwait(true);
            PreviewBoard? board = request.Board is { } folder ? new PreviewBoard(folder, address) : null;
            desk.Begin(request.SessionId.ToString(), address, origin, key, request.Name ?? address.AbsolutePath.TrimStart('/'), board, null);
            return await LoadedAsync(request, "Opened", browser.LoadAsync(address, cancellationToken), cancellationToken).ConfigureAwait(true);
        }

        string? refusal = desk.Page.SessionId is null ? PreviewWords.NothingOpen
            : !string.Equals(desk.Page.SessionId, request.SessionId.ToString(), StringComparison.Ordinal) ? PreviewWords.OtherChat
            : !desk.Page.IsOpen ? PreviewWords.Closed
            : request.Name is { } asked && !string.Equals(Plain(asked), Plain(desk.Page.Name), StringComparison.OrdinalIgnoreCase) ? PreviewWords.NotShown(asked, desk.Page.Name)
            : null;
        if (refusal is not null)
        {
            return PreviewDesk.Refused(request, refusal);
        }

        if (desk.Page.Board is { } shown)
        {
            return await OnBoardAsync(browser, shown, request, cancellationToken).ConfigureAwait(true);
        }

        if (request.Frame is not null)
        {
            return PreviewDesk.Refused(request, PreviewWords.NoBoard);
        }

        switch (request.Action)
        {
            case PreviewActions.Reload:
                return await LoadedAsync(request, "Reloaded", browser.ReloadAsync(cancellationToken), cancellationToken).ConfigureAwait(true);
            case PreviewActions.Text:
                return desk.Answered(request, await TextAsync(browser, cancellationToken).ConfigureAwait(true));
            case PreviewActions.Tree:
                return desk.Answered(request, PreviewReads.ScriptResult(PreviewReads.Evaluated(await browser.EvaluateAsync(PreviewScripts.Tree, cancellationToken).ConfigureAwait(true)).Value));
            case PreviewActions.Console:
                (IReadOnlyList<PreviewLine> logged, int lost) = desk.Page.TakeConsole();
                return desk.Answered(request, PreviewReads.Lines(logged, lost, "No console messages since the last read."));
            case PreviewActions.Requests:
                return Requests(request);
            case PreviewActions.Script:
                return Script(request, await browser.EvaluateAsync(PreviewScripts.Script(request.Code ?? string.Empty), cancellationToken).ConfigureAwait(true));
            case PreviewActions.Picture:
                return await _pictures.PageShotAsync(browser, request, cancellationToken).ConfigureAwait(true);
            default:
                return PreviewDesk.Refused(request, "The preview does not know the action " + request.Action + ".");
        }
    }

    /// <summary>An action on the board: the board's listing, or one frame read on its own, as a page is.</summary>
    private async Task<PreviewAnswerBody> OnBoardAsync(IPreviewBrowser browser, PreviewBoard board, PreviewRequestBody request, CancellationToken cancellationToken)
    {
        switch (request.Action)
        {
            case PreviewActions.Reload:
                return await LoadedAsync(request, "Reloaded", browser.ReloadAsync(cancellationToken), cancellationToken).ConfigureAwait(true);
            case PreviewActions.Requests:
                return Requests(request);
            case PreviewActions.Text when request.Frame is null:
                return desk.Answered(request, board.Text());
            case PreviewActions.Console when request.Frame is null:
                (IReadOnlyList<PreviewLine> logged, int lost) = desk.Page.TakeConsole();
                return desk.Answered(request, PreviewReads.Lines(logged, lost, "No console messages since the last read."));
            case PreviewActions.Tree or PreviewActions.Script when request.Frame is null:
                return PreviewDesk.Refused(request, PreviewWords.NeedsFrame(request.Action));
            case PreviewActions.Picture when request.Frame is null:
                return await _pictures.PageShotAsync(browser, request, cancellationToken).ConfigureAwait(true);
        }

        if (board.FrameOf(request.Frame) is not { } file)
        {
            return PreviewDesk.Refused(request, board.IsMockups ? PreviewWords.NoMockup(request.Frame!) : PreviewWords.NoFrame(request.Frame!, board.Folder));
        }

        if (string.Equals(request.Action, PreviewActions.Console, StringComparison.Ordinal))
        {
            return desk.Answered(request, PreviewReads.Lines(desk.Page.TakeConsole(file), 0, "No console messages from " + file + " since the last read."));
        }

        if (string.Equals(request.Action, PreviewActions.Picture, StringComparison.Ordinal))
        {
            return await _pictures.FrameShotAsync(browser, board, file, request, cancellationToken).ConfigureAwait(true);
        }

        if (request.Action is not (PreviewActions.Text or PreviewActions.Tree or PreviewActions.Script))
        {
            return PreviewDesk.Refused(request, "The preview does not know the action " + request.Action + ".");
        }

        string expression = request.Action switch
        {
            PreviewActions.Text => PreviewScripts.Text,
            PreviewActions.Tree => PreviewScripts.Tree,
            _ => PreviewScripts.Script(request.Code ?? string.Empty),
        };
        string? evaluated;
        try
        {
            evaluated = await browser.EvaluateInFrameAsync(expression, address => string.Equals(board.MockupOf(address), file, StringComparison.OrdinalIgnoreCase), cancellationToken).ConfigureAwait(true);
        }
        catch (Exception gone) when (gone is not OperationCanceledException and not OutOfMemoryException)
        {
            // The frame's document went while the browser ran the read, as when the mockup's own script left its page.
            return PreviewDesk.Refused(request, PreviewWords.FrameLeft(file));
        }

        if (evaluated is null)
        {
            return PreviewDesk.Refused(request, PreviewWords.FrameNotReady(file));
        }

        return request.Action switch
        {
            PreviewActions.Text => desk.Answered(request, PreviewReads.Evaluated(evaluated) is ({ } facts, _) ? PreviewReads.Text(facts) : "The frame could not be read."),
            PreviewActions.Tree => desk.Answered(request, PreviewReads.ScriptResult(PreviewReads.Evaluated(evaluated).Value)),
            _ => Script(request, evaluated),
        };
    }

    private PreviewAnswerBody Requests(PreviewRequestBody request)
    {
        (IReadOnlyList<PreviewLine> requested, int dropped) = desk.Page.TakeRequests();
        return desk.Answered(request, PreviewReads.Lines(requested, dropped, "No requests since the last read."));
    }

    private PreviewAnswerBody Script(PreviewRequestBody request, string evaluated)
    {
        (System.Text.Json.JsonElement? value, string? thrown) = PreviewReads.Evaluated(evaluated);
        return thrown is null ? desk.Answered(request, PreviewReads.ScriptResult(value)) : PreviewDesk.Refused(request, "The script threw: " + thrown);
    }

    private async Task<PreviewAnswerBody> LoadedAsync(PreviewRequestBody request, string verb, Task<string?> loading, CancellationToken cancellationToken)
    {
        if (await loading.ConfigureAwait(true) is { } failed)
        {
            return PreviewDesk.Refused(request, PreviewWords.NotLoaded(failed));
        }

        if (desk.Page.Board is { } board)
        {
            await SettledAsync(cancellationToken).ConfigureAwait(true);
            return desk.Answered(request, $"{verb} {(board.IsMockups ? "the mockup board" : "the board of " + board.Folder + "/")}. {PreviewReads.ConsoleCount(desk.Page.PeekConsole())}\n\n{board.Text()}");
        }

        string text = await TextAsync(desk.Browser!, cancellationToken).ConfigureAwait(true);
        return desk.Answered(request, $"{verb} {desk.Page.Name}. {PreviewReads.ConsoleCount(desk.Page.PeekConsole())}\n\n{text}");
    }

    /// <summary>Waits until the board said every frame has loaded, or <see cref="PreviewDesk.SettleTime"/> passed, whichever is first.</summary>
    private async Task SettledAsync(CancellationToken cancellationToken)
    {
        Task settled = desk.PendingBoard;
        if (settled.IsCompleted)
        {
            return;
        }

        try
        {
            _ = await Task.WhenAny(settled, Task.Delay(PreviewDesk.SettleTime, time, cancellationToken)).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // The request's own time is up; its caller answers for it.
        }
    }

    private static async Task<string> TextAsync(IPreviewBrowser browser, CancellationToken cancellationToken)
    {
        (System.Text.Json.JsonElement? facts, string? thrown) = PreviewReads.Evaluated(await browser.EvaluateAsync(PreviewScripts.Text, cancellationToken).ConfigureAwait(true));
        return facts is { } read ? PreviewReads.Text(read) : "The page could not be read: " + (thrown ?? "it returned nothing");
    }

    /// <summary>A page's name as it is compared with a target: forward slashes, none at either end; a board <c>mockups/</c> is <c>mockups</c>.</summary>
    private static string Plain(string name) => name.Replace('\\', '/').Trim('/');

    internal static async Task AttachAsync(HostConnection connection)
    {
        try
        {
            _ = await connection.CallAsync<EmptyBody, EmptyBody>(PreviewMethods.Attach, new EmptyBody(), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception refused) when (refused is HostCallException or IOException or ObjectDisposedException)
        {
            // A Host without previews, or a connection that ended: the sessions are not offered the tool, and say so themselves.
        }
    }

    /// <summary>Runs the action on the UI thread, within its time, and sends the answer; an answer the Host no longer waits for is dropped.</summary>
    internal async Task AnswerAsync(HostConnection connection, PreviewRequestBody request)
    {
        PreviewAnswerBody answer = await DispatchAsync(request).ConfigureAwait(false);
        try
        {
            _ = await connection.CallAsync<PreviewAnswerBody, PreviewAnswerResultBody>(PreviewMethods.Answer, answer, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception gone) when (gone is HostCallException or IOException or ObjectDisposedException)
        {
            // The connection ended meanwhile: the Host has already ended the call.
        }
    }

    // Include time in the dispatch queue, even when a closing window no longer accepts posts.
    internal async Task<PreviewAnswerBody> DispatchAsync(PreviewRequestBody request)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(Math.Clamp(request.TimeoutMs, 1_000, 60_000)), time);
        CancellationToken token = deadline.Token;
        var answered = new TaskCompletionSource<PreviewAnswerBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(() =>
        {
            if (!token.IsCancellationRequested)
            {
                _ = RunIntoAsync(request, answered, token);
            }
        });
        try
        {
            return await answered.Task.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return PreviewDesk.Refused(request, "The preview did not finish in time.");
        }
    }

    /// <summary>
    /// Runs one pane request, but always settles <paramref name="answered"/> within the request deadline even when the browser's
    /// DevTools call ignores cancellation. WebView2 can leave an evaluation pending after its cancellation token is signalled;
    /// waiting directly for that task would otherwise strand both the Host's preview request and the model turn.
    /// </summary>
    internal async Task RunIntoAsync(PreviewRequestBody request, TaskCompletionSource<PreviewAnswerBody> answered, CancellationToken cancellationToken)
    {
        TimeSpan limit = TimeSpan.FromMilliseconds(Math.Clamp(request.TimeoutMs, 1_000, 60_000));
        try
        {
            Task<PreviewAnswerBody> running = RunAsync(request, cancellationToken);
            try
            {
                answered.TrySetResult(await running.WaitAsync(limit, time, cancellationToken).ConfigureAwait(true));
            }
            catch (Exception failure) when (failure is TimeoutException or OperationCanceledException)
            {
                Observe(running);
                answered.TrySetResult(PreviewDesk.Refused(request, "The preview did not finish in time."));
            }
        }
        catch (OperationCanceledException)
        {
            answered.TrySetResult(PreviewDesk.Refused(request, "The preview did not finish in time."));
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            // Whatever the browser threw, the call ends with its words and never waits for an answer that will not come.
            answered.TrySetResult(PreviewDesk.Refused(request, "The preview failed: " + failed.Message));
        }
    }

    /// <summary>Observes a late browser failure after the Host was already given the bounded timeout result.</summary>
    internal static void Observe(Task task) =>
        _ = task.ContinueWith(static completed => _ = completed.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
}
