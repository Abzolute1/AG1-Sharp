using System.Globalization;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The session's board of mockups in the pane (the owner's request of 2026-12-10), which the preview desk owns: a <c>mockup</c> call brings
/// the board forward, loaded once and kept, and fitted to the mockup just stored, which the board loads behind the version shown and swaps in
/// without a blank moment; the answer waits until that version has loaded, at most <see cref="PreviewDesk.SettleTime"/>, and says whether it
/// did, its script errors, and what else the board shows. What the owner does on the board (point, Approve, Ask for changes, Save, a
/// mockup's sendPrompt) is said through <see cref="Said"/>; a card's Show, and a Save's web page or picture, are asked of it here.
/// </summary>
public sealed class MockupDesk
{
    /// <summary>How many of a mockup's script errors its answer quotes.</summary>
    public const int QuotedErrors = 3;

    /// <summary>How long a word for the owner stays in the line under the pane's header.</summary>
    public static readonly TimeSpan ToldFor = TimeSpan.FromSeconds(8);

    private readonly PreviewDesk _desk;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private Wanted? _showing;
    private long _told;
    private ITimer? _forget;

    internal MockupDesk(PreviewDesk desk, IUiDispatcher ui, TimeProvider time) => (_desk, _ui, _time) = (desk, ui, time);

    /// <summary>
    /// The session's board of mockups said something for the message box: the owner approved a mockup, a mockup called sendPrompt, the owner
    /// pointed at a mockup or asked for changes to it, which names it and its version in the message, or the owner pressed Save on one.
    /// </summary>
    public event EventHandler<MockupSaidEventArgs>? Said;

    private PreviewPage Page => _desk.Page;

    /// <summary>
    /// The owner's Show on a mockup's card in the conversation: the session's board of mockups in the pane, fitted to that version of the
    /// mockup, opened without a model when it is not shown already. Null once asked of the board, or the words of why it was not.
    /// Called on the UI thread.
    /// </summary>
    public async Task<string?> ShowAsync(string sessionId, string name, int version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        if (_desk.Browser is not { } browser || _desk.Connection is not { } connection)
        {
            return PreviewWords.NoPane;
        }

        if (!MockupLimits.IsName(name) || version is < 1 or > MockupLimits.MostVersions)
        {
            return PreviewWords.NoMockup(name);
        }

        string file = BoardLayouts.MockupFileOf(name);
        if (Page is { IsOpen: true, Board.IsMockups: true } && string.Equals(Page.SessionId, sessionId, StringComparison.Ordinal))
        {
            browser.Post(BoardMessages.Show(file, version));
            return null;
        }

        PreviewBoardResultBody answer;
        try
        {
            answer = await connection.CallAsync<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, new PreviewBoardBody(SessionId.Parse(sessionId), Open: true, Mockups: true), cancellationToken).ConfigureAwait(true);
        }
        catch (HostCallException refused)
        {
            return refused.Message;
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException)
        {
            return "The background service could not be reached, so the mockup was not shown.";
        }

        if (!Uri.TryCreate(answer.Location, UriKind.Absolute, out Uri? address) || answer.Origin is not { } origin || answer.Key is not { } key)
        {
            return PreviewWords.NoPane;
        }

        await _desk.LeaveBoardAsync().ConfigureAwait(true);
        _desk.Begin(sessionId, address, origin, key, PreviewActions.MockupsTarget, new PreviewBoard(answer.Folder, address), null);
        _showing = new Wanted(file, version);
        return await browser.LoadAsync(address, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// A card's Show for <paramref name="sessionId"/>: why the mockup could not be shown is said in the pane when it is shown, and returned
    /// for the card to say otherwise.
    /// </summary>
    public Func<string, int, Task<string?>> ShowFor(string sessionId, CancellationToken life) =>
        async (name, version) => await ShowAsync(sessionId, name, version, life).ConfigureAwait(true) is { } why && !TellOwner(why) ? why : null;

    /// <summary>
    /// Says <paramref name="words"/> for the owner in the line under the pane's header for <see cref="ToldFor"/>, as the pane says a page
    /// that tried to leave (2026-12-10); false when the pane is not shown, so the caller says it where the owner is. Called on the UI thread.
    /// </summary>
    public bool TellOwner(string words)
    {
        ArgumentNullException.ThrowIfNull(words);
        if (!Page.IsOpen)
        {
            return false;
        }

        Page.Tell(words);
        Forget(words, ++_told);
        return true;
    }

    /// <summary>
    /// The owner keeps a mockup as a web page (2026-12-10): version <paramref name="version"/> of it as the board serves it, a page whole in
    /// itself, its base stylesheet and script inline; null when the session's board is not shown or does not have it. Called on the UI thread.
    /// </summary>
    public async Task<string?> PageAsync(string name, int version, CancellationToken cancellationToken)
    {
        if (_desk.Browser is not { } browser || Page.Board is not { IsMockups: true } || !MockupLimits.IsName(name) || version is < 1 or > MockupLimits.MostVersions)
        {
            return null;
        }

        string fetch = string.Create(CultureInfo.InvariantCulture, $"fetch('{name}.html?v={version}', {{ cache: 'no-store' }}).then((r) => r.ok ? r.text() : null)");
        (System.Text.Json.JsonElement? page, _) = PreviewReads.Evaluated(await browser.EvaluateAsync(fetch, cancellationToken).ConfigureAwait(true));
        return page is { ValueKind: System.Text.Json.JsonValueKind.String } text ? text.GetString() : null;
    }

    /// <summary>
    /// The owner keeps a mockup as a picture (2026-12-10): its frame at its own size, as it shows now, always as a PNG whatever its size;
    /// null when the session's board does not show that mockup loaded. Called on the UI thread.
    /// </summary>
    public async Task<byte[]?> PictureAsync(string name, CancellationToken cancellationToken)
    {
        string file = BoardLayouts.MockupFileOf(name);
        if (_desk.Browser is not { } browser || Page.Board is not { IsMockups: true } board
            || board.State?.Frames.FirstOrDefault(frame => frame.File.Equals(file, StringComparison.OrdinalIgnoreCase)) is not { Loaded: true })
        {
            return null;
        }

        string? data = await PreviewPictures.PosedAsync(
            browser,
            file,
            async (part, ratio) => PreviewShots.Data(await browser.DevToolsAsync(PreviewShots.Capture, PreviewShots.Clip(part.X, part.Y, part.Width, part.Height, ratio, beyond: false), cancellationToken).ConfigureAwait(true)),
            cancellationToken).ConfigureAwait(true);
        try
        {
            return data is { Length: > 0 } ? Convert.FromBase64String(data) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Shows the session's board of mockups on the version the Host just stored, and answers once it has loaded.</summary>
    internal async Task<PreviewAnswerBody> CallAsync(IPreviewBrowser browser, PreviewRequestBody request, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(request.Location, UriKind.Absolute, out Uri? address) || request.Origin is not { } origin || request.Key is not { } key
            || request.Board is not { } folder || BoardLayouts.MockupsSessionOf(folder) is null || request.Frame is not { } file || BoardLayouts.MockupNameOf(file) is null
            || request.Version < 1)
        {
            return PreviewDesk.Refused(request, PreviewWords.NoPane);
        }

        if (_desk.PrepareSessionAsync is { } prepare)
        {
            await prepare(request.SessionId.ToString(), cancellationToken).ConfigureAwait(true);
        }

        string session = request.SessionId.ToString();
        var wanted = new Wanted(file, request.Version);
        _showing = wanted;

        // What an earlier version of this mockup logged is not this one's.
        _ = Page.TakeConsole(file);
        if (Page is { IsOpen: true, Board: { } shown } && string.Equals(shown.Folder, folder, StringComparison.Ordinal) && string.Equals(Page.SessionId, session, StringComparison.Ordinal))
        {
            browser.Post(BoardMessages.Show(file, request.Version));
        }
        else
        {
            await _desk.LeaveBoardAsync().ConfigureAwait(true);
            _desk.Begin(session, address, origin, key, PreviewActions.MockupsTarget, new PreviewBoard(folder, address), null);
            if (await browser.LoadAsync(address, cancellationToken).ConfigureAwait(true) is { } failed)
            {
                _showing = null;
                return PreviewDesk.Refused(request, PreviewWords.NotLoaded(failed));
            }
        }

        bool loaded;
        try
        {
            loaded = await Task.WhenAny(wanted.Done.Task, Task.Delay(PreviewDesk.SettleTime, _time, cancellationToken)).ConfigureAwait(true) == wanted.Done.Task;
        }
        catch (OperationCanceledException)
        {
            loaded = wanted.Done.Task.IsCompleted;
        }

        if (ReferenceEquals(_showing, wanted))
        {
            _showing = null;
        }

        return Page.Board is { IsMockups: true } board
            ? _desk.Answered(request, MockupText(board, file, loaded))
            : PreviewDesk.Refused(request, PreviewWords.Closed);
    }

    /// <summary>The board's page has started: the mockup a call or the owner's Show waits for is asked of it.</summary>
    internal void Ready(IPreviewBrowser? browser)
    {
        if (_showing is { } wanted)
        {
            browser?.Post(BoardMessages.Show(wanted.File, wanted.Version));
        }
    }

    /// <summary>
    /// The board said where its frames are: the mockup a call or the owner's Show waits for has loaded once its frame shows that version or
    /// a later one, and the board is not asked to show it again.
    /// </summary>
    internal void Showing(BoardState state)
    {
        if (_showing is { } wanted
            && state.Frames.Any(frame => frame.File.Equals(wanted.File, StringComparison.OrdinalIgnoreCase) && frame.Loaded && frame.Version >= wanted.Version))
        {
            _showing = null;
            wanted.Done.TrySetResult();
        }
    }

    /// <summary>What the owner did on the session's board of mockups, said for the message box; false for what is not the owner's.</summary>
    internal bool Heard(PreviewBoard board, string session, BoardMessage message)
    {
        switch (message)
        {
            case BoardPick pick:
                Refer(board, session, pick.File, pick.File is { } shown ? board.State?.Frames.FirstOrDefault(frame => frame.File.Equals(shown, StringComparison.OrdinalIgnoreCase))?.Version : null, focus: false);
                return true;
            case BoardAsk ask:
                Refer(board, session, ask.File, ask.Version, focus: true);
                return true;
            case BoardApprove approve:
                Said?.Invoke(this, new MockupSaidEventArgs(session, MockupSaidKind.Approve, MockupWords.Approval(board.NameOf(approve.File), approve.Version)));
                return true;
            case BoardKeep keep when BoardLayouts.MockupNameOf(keep.File) is { } kept:
                Said?.Invoke(this, new MockupSaidEventArgs(session, MockupSaidKind.Keep, null) { Reference = new MockupReference(kept, keep.Version, TitleOf(board, keep.File)) });
                return true;
            case BoardPrompt prompt:
                Said?.Invoke(this, new MockupSaidEventArgs(session, MockupSaidKind.Prompt, prompt.Text));
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Takes <paramref name="words"/> out of the notice line once <see cref="ToldFor"/> has passed, unless later words took their place: the
    /// time's own timer posts it to the UI thread, so a test's time that is advanced sees it done when the advance returns.
    /// </summary>
    private void Forget(string words, long told)
    {
        _forget?.Dispose();
        _forget = _time.CreateTimer(
            _ => _ui.Post(() =>
            {
                if (told == _told)
                {
                    Page.Untell(words);
                }
            }),
            null,
            ToldFor,
            Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// What the pane says of a mockup it showed: whether it loaded, its first script errors, quoted so that they can be fixed at once, and
    /// the other mockups the board shows.
    /// </summary>
    private string MockupText(PreviewBoard board, string file, bool loaded)
    {
        string name = board.NameOf(file);
        var text = new StringBuilder();
        List<PreviewLine> errors = [.. Page.PeekConsole().Where(line => string.Equals(line.Frame, file, StringComparison.OrdinalIgnoreCase) && line.Kind is "error" or "assert")];
        if (!loaded)
        {
            text.Append(CultureInfo.InvariantCulture, $"It had not finished loading after {PreviewDesk.SettleTime.TotalSeconds:0} seconds; read it in a moment with preview text and frame: {name}.");
        }
        else if (errors.Count == 0)
        {
            text.Append("It loaded with no script errors.");
        }
        else
        {
            text.Append(CultureInfo.InvariantCulture, $"It loaded with {(errors.Count == 1 ? "1 script error" : errors.Count + " script errors")}; fix {(errors.Count == 1 ? "it" : "them")} and show it again:");
            foreach (PreviewLine line in errors.Take(QuotedErrors))
            {
                text.Append('\n').Append(line.Where is null ? $"[{line.Kind}] {line.Text}" : $"[{line.Kind}] {line.Text} ({line.Where})");
            }
        }

        List<BoardFrameState> others = [.. (board.State?.Frames ?? []).Where(frame => !frame.File.Equals(file, StringComparison.OrdinalIgnoreCase)).OrderBy(static frame => frame.File, StringComparer.Ordinal)];
        if (others.Count > 0)
        {
            text.Append("\nAlso on the board: ").AppendJoin("; ", others.Select(board.Line)).Append('.');
        }

        return text.ToString();
    }

    /// <summary>
    /// The owner pointed at a mockup, or asked for changes to it: the message names it and the version its frame shows, in the place of
    /// the one named before; a point at the empty board takes it off. Asking also puts the owner in the message box.
    /// </summary>
    private void Refer(PreviewBoard board, string session, string? file, int? version, bool focus)
    {
        MockupReference? reference = file is not null && version is { } shown && BoardLayouts.MockupNameOf(file) is { } name
            ? new MockupReference(name, shown, TitleOf(board, file))
            : null;
        Said?.Invoke(this, new MockupSaidEventArgs(session, focus ? MockupSaidKind.Ask : MockupSaidKind.Point, null) { Reference = reference });
    }

    /// <summary>The title a frame of the board shows; its mockup's name when it has none of its own.</summary>
    private static string TitleOf(PreviewBoard board, string file) =>
        board.State?.Frames.FirstOrDefault(frame => frame.File.Equals(file, StringComparison.OrdinalIgnoreCase))?.Title is { Length: > 0 } title ? title : board.NameOf(file);

    /// <summary>A mockup a call waits to see loaded: its frame's file and the version stored.</summary>
    private sealed class Wanted(string file, int version)
    {
        public string File { get; } = file;

        public int Version { get; } = version;

        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
