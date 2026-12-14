using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The desktop's side of the preview (design spec P9.0, plan revision 167): once its pane is made, it attaches the connection as the
/// Host's pane; each <c>preview.requested</c> is run in the pane on the UI thread and answered with <c>preview.answer</c>, with what the page
/// refused since the last answer; and each address the page reaches for beyond its own files is put to the Host with <c>preview.site</c>
/// before it is let through. The pane shows one page, of the chat that last opened one; its header's tabs (<see cref="PreviewTabs"/>) bring
/// back that chat's other pages. A page may be a mockup board (P9.0b, plan revision
/// 177), which the owner opens too, without a model: what the board says comes here, its layout goes to the Host shortly after each gesture,
/// and a frame the model names is read on its own.
/// </summary>
public sealed partial class PreviewDesk : ObservableObject
{
    /// <summary>How long after the board last said where its frames lie the layout is kept: a gesture's end, not each step of it.</summary>
    public static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>How long the answer to opening a board waits for its frames to load, at most.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(5);

    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private HostConnection? _connection;
    private readonly BoardSaves _saves;
    private IPreviewBrowser? _browser;
    private TaskCompletionSource? _settled;
    private string? _reselect;
    private string? _theme;

    public PreviewDesk(IUiDispatcher ui, TimeProvider? time = null)
    {
        _ui = ui;
        _time = time ?? TimeProvider.System;
        _saves = new BoardSaves(() => _connection, _time);
        Mockup = new MockupDesk(this, ui, _time);
        Tabs = new PreviewTabs(this);
        Page.MarksChanged += (_, _) => _ui.Post(PostMarks);
        Page.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(PreviewPage.IsOpen), StringComparison.Ordinal))
            {
                Offer();
            }
        };
    }

    /// <summary>The page the pane shows.</summary>
    public PreviewPage Page { get; } = new();

    /// <summary>The session's board of mockups (2026-12-10): the <c>mockup</c> tool's calls, and what the owner does on the board.</summary>
    public MockupDesk Mockup { get; }

    /// <summary>The strip of tabs in the pane's header (2026-12-13): the pages the chat shown showed, and its board of mockups.</summary>
    public PreviewTabs Tabs { get; }

    internal IPreviewBrowser? Browser => _browser;

    internal HostConnection? Connection => _connection;

    /// <summary>
    /// An optional native-owner preparation step before this desk opens a page for a session. The supervised invisible desktop uses it to
    /// select and lay out the requesting session before WebView2 is asked to paint; ordinary desktop owners leave it unset and preserve
    /// the person's current selection.
    /// </summary>
    internal Func<string, CancellationToken, Task>? PrepareSessionAsync { get; set; }

    /// <summary>How many mockups the selected chat's <c>mockups</c> folder holds, for the offer to open its board; 0 offers nothing.</summary>
    [ObservableProperty]
    public partial int Mockups { get; private set; }

    /// <summary>
    /// The owner pointed at a mockup on the board, or at none (plan revision 184, row D-P8-107): its path in the workspace, such as
    /// <c>mockups/home.html</c>, for the message box to name, or null to take the board's file out of it again.
    /// </summary>
    public event EventHandler<PickedEventArgs>? Picked;

    /// <summary>The owner pressed Ctrl+Shift+E in the page or a frame, to give the preview the whole window, or the chat back.</summary>
    public event EventHandler? WideAsked;

    /// <summary>The owner pressed Ctrl+Shift+P in the page or a frame, to hide the preview (row D-P8-117).</summary>
    public event EventHandler? ToggleAsked;

    /// <summary>The pane was made: from now on, the Host may send it pages.</summary>
    public void Show(IPreviewBrowser browser)
    {
        HostConnection? connection;
        lock (_gate)
        {
            (_browser, connection) = (browser, _connection);
        }

        if (connection is not null)
        {
            _ = AttachAsync(connection);
        }
    }

    /// <summary>A new connection to the Host: the pane attaches on it, if it is made.</summary>
    public void Use(HostConnection connection)
    {
        bool shown;
        lock (_gate)
        {
            (_connection, shown) = (connection, _browser is not null);
        }

        if (shown)
        {
            _ = AttachAsync(connection);
        }
    }

    /// <summary>The connection ended: the Host has let the pane go, and asks nothing more of it until the next.</summary>
    public void Lost() => _connection = null;

    /// <summary>An event of the connection: an action for the pane is run, and answered on the connection it came on.</summary>
    public void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.Equals(envelope.Method, PreviewMethods.Requested, StringComparison.Ordinal) && _connection is { } connection)
        {
            _ = AnswerAsync(connection, IpcBody.Decode<PreviewRequestBody>(envelope.Body));
        }
    }

    /// <summary>Whether the page may load <paramref name="location"/>, another site: the Host decides, asking the user when the chat's level says so.</summary>
    public async Task<PreviewSiteResultBody> SiteAsync(string location, CancellationToken cancellationToken)
    {
        if (_connection is not { } connection || Page.SessionId is not { } session)
        {
            return new PreviewSiteResultBody(false, PreviewReasons.NotAllowed);
        }

        try
        {
            return await connection.CallAsync<PreviewSiteBody, PreviewSiteResultBody>(PreviewMethods.Site, new PreviewSiteBody(SessionId.Parse(session), location), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            return new PreviewSiteResultBody(false, PreviewReasons.NotAllowed);
        }
    }

    /// <summary>
    /// Counts the mockups of <paramref name="sessionId"/>'s <c>mockups</c> folder, for the offer to open its board; 0 when there is no
    /// session, no connection, or the Host does not say.
    /// </summary>
    public async Task RefreshOfferAsync(string? sessionId, CancellationToken cancellationToken)
    {
        int count = 0;
        if (sessionId is not null && _connection is { } connection)
        {
            try
            {
                PreviewBoardResultBody answer = await connection.CallAsync<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, new PreviewBoardBody(SessionId.Parse(sessionId)), cancellationToken).ConfigureAwait(false);
                count = answer.Count;
            }
            catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException or OperationCanceledException or FormatException)
            {
                // A Host without boards, or a connection that ended: nothing is offered.
            }
        }

        _ui.Post(() => Mockups = count);
    }

    /// <summary>
    /// The owner opens the board of <paramref name="sessionId"/>'s <c>mockups</c> folder in the pane, without a model; null once it has
    /// loaded, or the words of why it did not. Called on the UI thread.
    /// </summary>
    public async Task<string?> OpenBoardAsync(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        if (_browser is not { } browser || _connection is not { } connection)
        {
            return PreviewWords.NoPane;
        }

        PreviewBoardResultBody answer;
        try
        {
            answer = await connection.CallAsync<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, new PreviewBoardBody(SessionId.Parse(sessionId), Open: true), cancellationToken).ConfigureAwait(true);
        }
        catch (HostCallException refused)
        {
            return refused.Message;
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException)
        {
            return "The background service could not be reached, so the board was not opened.";
        }

        if (!Uri.TryCreate(answer.Location, UriKind.Absolute, out Uri? address) || answer.Origin is not { } origin || answer.Key is not { } key)
        {
            return PreviewWords.NoPane;
        }

        await LeaveBoardAsync().ConfigureAwait(true);
        Begin(sessionId, address, origin, key, answer.Folder + "/", new PreviewBoard(answer.Folder, address), null);
        return await browser.LoadAsync(address, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// What the board's own page said, already checked by the browser for coming from the board's top document; anything not of the board's
    /// shapes is dropped. Called on the UI thread.
    /// </summary>
    public void Said(string json)
    {
        if (Page.Board is not { } board || BoardMessages.Parse(json) is not { } message)
        {
            return;
        }

        switch (message)
        {
            case BoardReady:
                if (_theme is { } theme)
                {
                    _browser?.Post(theme);
                }

                PostMarks();
                Mockup.Ready(_browser);
                break;
            case BoardState state:
                Page.BoardSaid(state);
                Mockup.Showing(state);
                if (_reselect is { } reselect && state.Frames.Any(frame => frame.File.Equals(reselect, StringComparison.OrdinalIgnoreCase)))
                {
                    _reselect = null;
                    _browser?.Post(BoardMessages.Select(reselect));
                }

                if (state.Frames.All(static frame => frame.Loaded))
                {
                    _settled?.TrySetResult();
                }

                _saves.Later(board, Page.SessionId);
                break;
            case BoardMessage owners when board.IsMockups && Page.SessionId is { } session && Mockup.Heard(board, session, owners):
                break;
            case BoardPick pick when Page.SessionId is { } session:
                Picked?.Invoke(this, new PickedEventArgs(pick.File is { } file ? board.Folder + "/" + file : null, session));
                break;
            case BoardOpen open:
                _ = OpenAtFullSizeAsync(open.File);
                break;
            case BoardAway away:
                // The board's policy (frame-src 'self') stops a frame going to another site before the browser asks the desktop, so the
                // board reports it: the console and the model are told, as for a page.
                Page.NavigationRefused(away.Address);
                break;
        }
    }

    /// <summary>
    /// The owner pressed one of the pane's own keys inside the page or one of its frames (<see cref="PreviewKeys"/>): Ctrl+Shift+E asks for
    /// the whole window, and Esc in a frame of the board ends its use, whatever the mockup does with the key. Called on the UI thread.
    /// </summary>
    public void KeyPressed(string key)
    {
        if (string.Equals(key, PreviewKeys.Wide, StringComparison.Ordinal))
        {
            WideAsked?.Invoke(this, EventArgs.Empty);
        }
        else if (string.Equals(key, PreviewKeys.Toggle, StringComparison.Ordinal))
        {
            ToggleAsked?.Invoke(this, EventArgs.Empty);
        }
        else if (string.Equals(key, PreviewKeys.Escape, StringComparison.Ordinal) && Page.Board is not null)
        {
            _browser?.Post(BoardMessages.Command("release"));
        }
    }

    /// <summary>The pane's header asks the board to fit everything, show 100%, or fit the selected frame.</summary>
    public void Command(string name)
    {
        if (Page.IsBoard)
        {
            _browser?.Post(BoardMessages.Command(name));
        }
    }

    /// <summary>The app's theme, for the board: its colours by role, each <c>#rrggbb</c>; sent at once to a board shown, and to each board that starts.</summary>
    public void Theme(IReadOnlyDictionary<string, string> colors, bool dark)
    {
        _theme = BoardMessages.Theme(colors, dark);
        if (Page.IsBoard)
        {
            _browser?.Post(_theme);
        }
    }

    /// <summary>
    /// Opens a mockup of the board alone, at full size, as an ordinary page; the header then offers the way back. The layout is kept first.
    /// </summary>
    public async Task<string?> OpenAtFullSizeAsync(string file)
    {
        if (_browser is not { } browser || Page.Board is not { } board || Page.SessionId is not { } session || Page.Origin is not { } origin || Page.Key is not { } key)
        {
            return null;
        }

        await LeaveBoardAsync().ConfigureAwait(true);
        Uri address = board.AddressOf(file);
        Begin(session, address, origin, key, board.Folder + "/" + file, null, board);
        return await browser.LoadAsync(address, CancellationToken.None).ConfigureAwait(true);
    }

    /// <summary>Goes back to the board a mockup was opened from, as it was: its layout from the Host, its selection from here.</summary>
    public async Task<string?> BackToBoardAsync()
    {
        if (_browser is not { } browser || Page.ReturnTo is not { } board || Page.SessionId is not { } session || Page.Origin is not { } origin || Page.Key is not { } key)
        {
            return null;
        }

        string? selected = board.State?.Selected;
        Begin(session, board.Address, origin, key, board.Folder + "/", board, null);
        _reselect = selected;
        return await browser.LoadAsync(board.Address, CancellationToken.None).ConfigureAwait(true);
    }

    /// <summary>The user closed the pane: a board's layout is kept at once.</summary>
    public void Closed()
    {
        _ = LeaveBoardAsync();
        Page.Close();
    }

    /// <summary>
    /// Runs one action in the pane and its answer, on the UI thread, where every step goes on: the browser is called there alone. Internal for
    /// the tests, which drive a fake browser. Each action starts the idle time again (<see cref="IdleTime"/>).
    /// </summary>
    internal async Task<PreviewAnswerBody> RunAsync(PreviewRequestBody request, CancellationToken cancellationToken)
    {
        try
        {
            bool woke = _browser is { } asleep && await WakeAsync(asleep, request, cancellationToken).ConfigureAwait(true);
            string? back = _browser is { } shown ? await Tabs.RestoreAsync(shown, request, cancellationToken).ConfigureAwait(true) : null;
            PreviewAnswerBody answer = await ActAsync(request, cancellationToken).ConfigureAwait(true);
            Tabs.Acted(request, answer);
            answer = back is null ? answer : PreviewTabs.Noted(answer, back);
            return woke ? Woken(answer) : answer;
        }
        finally
        {
            Rest();
        }
    }

    private async Task<PreviewAnswerBody> ActAsync(PreviewRequestBody request, CancellationToken cancellationToken)
    {
        if (_browser is not { } browser)
        {
            return Refused(request, PreviewWords.NoPane);
        }

        if (string.Equals(request.Action, PreviewActions.Mockup, StringComparison.Ordinal))
        {
            return await Mockup.CallAsync(browser, request, cancellationToken).ConfigureAwait(true);
        }

        if (string.Equals(request.Action, PreviewActions.Open, StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(request.Location, UriKind.Absolute, out Uri? address) || request.Origin is not { } origin || request.Key is not { } key)
            {
                return Refused(request, PreviewWords.NoPane);
            }

            if (PrepareSessionAsync is { } prepare)
            {
                await prepare(request.SessionId.ToString(), cancellationToken).ConfigureAwait(true);
            }

            await LeaveBoardAsync().ConfigureAwait(true);
            PreviewBoard? board = request.Board is { } folder ? new PreviewBoard(folder, address) : null;
            Begin(request.SessionId.ToString(), address, origin, key, request.Name ?? address.AbsolutePath.TrimStart('/'), board, null);
            return await LoadedAsync(request, "Opened", browser.LoadAsync(address, cancellationToken), cancellationToken).ConfigureAwait(true);
        }

        string? refusal = Page.SessionId is null ? PreviewWords.NothingOpen
            : !string.Equals(Page.SessionId, request.SessionId.ToString(), StringComparison.Ordinal) ? PreviewWords.OtherChat
            : !Page.IsOpen ? PreviewWords.Closed
            : request.Name is { } asked && !string.Equals(Plain(asked), Plain(Page.Name), StringComparison.OrdinalIgnoreCase) ? PreviewWords.NotShown(asked, Page.Name)
            : null;
        if (refusal is not null)
        {
            return Refused(request, refusal);
        }

        if (Page.Board is { } shown)
        {
            return await OnBoardAsync(browser, shown, request, cancellationToken).ConfigureAwait(true);
        }

        if (request.Frame is not null)
        {
            return Refused(request, PreviewWords.NoBoard);
        }

        switch (request.Action)
        {
            case PreviewActions.Reload:
                return await LoadedAsync(request, "Reloaded", browser.ReloadAsync(cancellationToken), cancellationToken).ConfigureAwait(true);
            case PreviewActions.Text:
                return Answered(request, await TextAsync(browser, cancellationToken).ConfigureAwait(true));
            case PreviewActions.Tree:
                return Answered(request, PreviewReads.ScriptResult(PreviewReads.Evaluated(await browser.EvaluateAsync(PreviewScripts.Tree, cancellationToken).ConfigureAwait(true)).Value));
            case PreviewActions.Console:
                (IReadOnlyList<PreviewLine> logged, int lost) = Page.TakeConsole();
                return Answered(request, PreviewReads.Lines(logged, lost, "No console messages since the last read."));
            case PreviewActions.Requests:
                return Requests(request);
            case PreviewActions.Script:
                return Script(request, await browser.EvaluateAsync(PreviewScripts.Script(request.Code ?? string.Empty), cancellationToken).ConfigureAwait(true));
            case PreviewActions.Picture:
                return await PageShotAsync(browser, request, cancellationToken).ConfigureAwait(true);
            default:
                return Refused(request, "The preview does not know the action " + request.Action + ".");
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
                return Answered(request, board.Text());
            case PreviewActions.Console when request.Frame is null:
                (IReadOnlyList<PreviewLine> logged, int lost) = Page.TakeConsole();
                return Answered(request, PreviewReads.Lines(logged, lost, "No console messages since the last read."));
            case PreviewActions.Tree or PreviewActions.Script when request.Frame is null:
                return Refused(request, PreviewWords.NeedsFrame(request.Action));
            case PreviewActions.Picture when request.Frame is null:
                return await PageShotAsync(browser, request, cancellationToken).ConfigureAwait(true);
        }

        if (board.FrameOf(request.Frame) is not { } file)
        {
            return Refused(request, board.IsMockups ? PreviewWords.NoMockup(request.Frame!) : PreviewWords.NoFrame(request.Frame!, board.Folder));
        }

        if (string.Equals(request.Action, PreviewActions.Console, StringComparison.Ordinal))
        {
            return Answered(request, PreviewReads.Lines(Page.TakeConsole(file), 0, "No console messages from " + file + " since the last read."));
        }

        if (string.Equals(request.Action, PreviewActions.Picture, StringComparison.Ordinal))
        {
            return await FrameShotAsync(browser, board, file, request, cancellationToken).ConfigureAwait(true);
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
            return Refused(request, PreviewWords.FrameLeft(file));
        }

        if (evaluated is null)
        {
            return Refused(request, PreviewWords.FrameNotReady(file));
        }

        return request.Action switch
        {
            PreviewActions.Text => Answered(request, PreviewReads.Evaluated(evaluated) is ({ } facts, _) ? PreviewReads.Text(facts) : "The frame could not be read."),
            PreviewActions.Tree => Answered(request, PreviewReads.ScriptResult(PreviewReads.Evaluated(evaluated).Value)),
            _ => Script(request, evaluated),
        };
    }

    private PreviewAnswerBody Requests(PreviewRequestBody request)
    {
        (IReadOnlyList<PreviewLine> requested, int dropped) = Page.TakeRequests();
        return Answered(request, PreviewReads.Lines(requested, dropped, "No requests since the last read."));
    }

    private PreviewAnswerBody Script(PreviewRequestBody request, string evaluated)
    {
        (System.Text.Json.JsonElement? value, string? thrown) = PreviewReads.Evaluated(evaluated);
        return thrown is null ? Answered(request, PreviewReads.ScriptResult(value)) : Refused(request, "The script threw: " + thrown);
    }

    private async Task<PreviewAnswerBody> LoadedAsync(PreviewRequestBody request, string verb, Task<string?> loading, CancellationToken cancellationToken)
    {
        if (await loading.ConfigureAwait(true) is { } failed)
        {
            return Refused(request, PreviewWords.NotLoaded(failed));
        }

        if (Page.Board is { } board)
        {
            await SettledAsync(cancellationToken).ConfigureAwait(true);
            return Answered(request, $"{verb} {(board.IsMockups ? "the mockup board" : "the board of " + board.Folder + "/")}. {PreviewReads.ConsoleCount(Page.PeekConsole())}\n\n{board.Text()}");
        }

        string text = await TextAsync(_browser!, cancellationToken).ConfigureAwait(true);
        return Answered(request, $"{verb} {Page.Name}. {PreviewReads.ConsoleCount(Page.PeekConsole())}\n\n{text}");
    }

    /// <summary>Waits until the board said every frame has loaded, or <see cref="SettleTime"/> passed, whichever is first.</summary>
    private async Task SettledAsync(CancellationToken cancellationToken)
    {
        if (_settled is not { } settled)
        {
            return;
        }

        try
        {
            _ = await Task.WhenAny(settled.Task, Task.Delay(SettleTime, _time, cancellationToken)).ConfigureAwait(true);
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

    /// <summary>A new page in the pane; for a board, a new wait for its frames.</summary>
    internal void Begin(string session, Uri address, string origin, string key, string name, PreviewBoard? board, PreviewBoard? returnTo)
    {
        _reselect = null;
        _settled = board is null ? null : new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Begin(session, address, origin, key, name, board, returnTo);
        Tabs.Shown(session, origin, key);
        Remember(session, new Kept(address, origin, key, name, board, returnTo));
    }

    /// <summary>The board is about to be left: a layout not yet kept is kept now.</summary>
    internal async Task LeaveBoardAsync()
    {
        if (Page.Board is { } board && Page.SessionId is { } session)
        {
            await _saves.NowAsync(board, session).ConfigureAwait(true);
        }
    }

    /// <summary>Tells a board shown which of its frames have a script error or did not load.</summary>
    private void PostMarks()
    {
        if (Page.Board is { } board)
        {
            _browser?.Post(BoardMessages.Marks(board.Marks()));
        }
    }

    /// <summary>An answer with what the page said, and what it was refused since the last answer.</summary>
    internal PreviewAnswerBody Answered(PreviewRequestBody request, string text) =>
        new(request.RequestId, Text: text, Origin: Page.Origin, Blocked: Page.TakeBlocked());

    internal static PreviewAnswerBody Refused(PreviewRequestBody request, string why) => new(request.RequestId, Refusal: why);

    /// <summary>A page's name as it is compared with a target: forward slashes, none at either end; a board <c>mockups/</c> is <c>mockups</c>.</summary>
    private static string Plain(string name) => name.Replace('\\', '/').Trim('/');

    private static async Task AttachAsync(HostConnection connection)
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
    private async Task AnswerAsync(HostConnection connection, PreviewRequestBody request)
    {
        using var time = new CancellationTokenSource(TimeSpan.FromMilliseconds(Math.Clamp(request.TimeoutMs, 1_000, 60_000)));
        var answered = new TaskCompletionSource<PreviewAnswerBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() => _ = RunIntoAsync(request, answered, time.Token));
        PreviewAnswerBody answer = await answered.Task.ConfigureAwait(false);
        try
        {
            _ = await connection.CallAsync<PreviewAnswerBody, PreviewAnswerResultBody>(PreviewMethods.Answer, answer, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception gone) when (gone is HostCallException or IOException or ObjectDisposedException)
        {
            // The connection ended meanwhile: the Host has already ended the call.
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
            Task deadline = Task.Delay(limit, _time, CancellationToken.None);
            if (await Task.WhenAny(running, deadline).ConfigureAwait(true) != running)
            {
                Observe(running);
                answered.TrySetResult(Refused(request, "The preview did not finish in time."));
                return;
            }

            answered.TrySetResult(await running.ConfigureAwait(true));
        }
        catch (OperationCanceledException)
        {
            answered.TrySetResult(Refused(request, "The preview did not finish in time."));
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            // Whatever the browser threw, the call ends with its words and never waits for an answer that will not come.
            answered.TrySetResult(Refused(request, "The preview failed: " + failed.Message));
        }
    }

    /// <summary>Observes a late browser failure after the Host was already given the bounded timeout result.</summary>
    private static void Observe(Task task) =>
        _ = task.ContinueWith(static completed => _ = completed.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
}
