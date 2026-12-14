using System.Collections.ObjectModel;
using System.ComponentModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The strip of tabs in the preview's header (2026-12-13; the owner: "in my preview panel I don't have any banners to switch between older
/// generated preview files"), for the chat whose page the pane shows: its board of mockups when it has some, and each page it showed, in the
/// order first shown. The list is the chat's own record (<see cref="PreviewTabOpens"/>) and what the pane showed in this run; only the tabs
/// the owner closed and the pages' titles are kept, by <see cref="PreviewTabMemory"/>. A click opens a tab the way the owner opens a board
/// today, through the Host and the pane's own rules. What the model acts on never changes silently: the next action of a chat whose pane
/// the owner turned to another tab loads the page the model last opened again first, and its answer says so (<see cref="SwitchedNote"/>).
/// </summary>
public sealed partial class PreviewTabs : ObservableObject
{
    private readonly PreviewDesk _desk;
    private readonly Dictionary<string, Chat> _chats = new(StringComparer.Ordinal);
    private PreviewTabMemory _memory = PreviewTabMemory.InMemory();
    private string? _session;

    internal PreviewTabs(PreviewDesk desk)
    {
        _desk = desk;
        Page.PropertyChanged += OnPageChanged;
    }

    /// <summary>
    /// What the model reads first in the answer of an action the page it last opened was loaded again for, after the owner turned the pane
    /// to another tab: what it did on the page before is gone.
    /// </summary>
    public static string SwitchedNote(string page) =>
        $"note: the owner had turned the preview to another page; {page} was loaded again before this action, so what was on it before (clicks, typed text, script state) is gone.";

    /// <summary>What a page's tab says when the app knows no file server of the chat to open it from, as after a restart with no mockups.</summary>
    public static string NeedsTheModel(string path) =>
        $"The preview cannot open {path} by itself until this chat's model has opened a page since the app started. Ask it to open {path}.";

    /// <summary>The tabs of the chat whose page the pane shows, in order: its board of mockups first.</summary>
    public ObservableCollection<PreviewTab> Items { get; } = [];

    /// <summary>Whether the header draws the strip: two tabs or more. One page alone keeps the header's plain title.</summary>
    [ObservableProperty]
    public partial bool HasStrip { get; private set; }

    private PreviewPage Page => _desk.Page;

    /// <summary>Where the closed tabs and the titles are kept; nowhere until the pane says (a test keeps them in memory).</summary>
    public void Keep(PreviewTabMemory memory)
    {
        ArgumentNullException.ThrowIfNull(memory);
        _memory = memory;
        Rebuild();
    }

    /// <summary>
    /// The chat's turns as the conversation read them: the pages its record says it opened join its strip, in order, and a tab the owner
    /// closed comes back when a later turn opened it again. Earlier reads are kept, so a shorter window of turns drops nothing. UI thread.
    /// </summary>
    public void Read(string session, IEnumerable<TurnItem> turns)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(turns);
        List<TurnItem> read = [.. turns];
        (IReadOnlyList<(string Key, long Stamp)> opens, int mockups) = PreviewTabOpens.Of(read);
        Chat chat = ChatOf(session);
        chat.Seen = Math.Max(chat.Seen, read.Count == 0 ? 0 : read.Max(static turn => turn.Seq));
        chat.Mockups = Math.Max(chat.Mockups, mockups);
        foreach ((string key, long stamp) in opens)
        {
            chat.Add(key, stamp);
            if (_memory.ClosedAt(session, key) is { } closed && stamp > closed)
            {
                _memory.Reopen(session, key);
            }
        }

        if (string.Equals(session, _session, StringComparison.Ordinal))
        {
            Rebuild();
        }
    }

    /// <summary>
    /// The owner's click on a tab: its page or board in the pane, opened as the owner opens a board today, through the Host for a board and
    /// at the chat's own file server for a page, under the pane's rules. Null once it loaded; else the words of why, also said in the pane.
    /// Nothing reaches the transcript. UI thread.
    /// </summary>
    public async Task<string?> OpenAsync(PreviewTab tab, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (_session is not { } session || _desk.Browser is not { } browser)
        {
            return PreviewWords.NoPane;
        }

        if (tab.IsCurrent && Page.IsOpen)
        {
            return null;
        }

        string? why = tab.IsMockups ? await BoardAsync(browser, session, new PreviewBoardBody(SessionId.Parse(session), Open: true, Mockups: true), PreviewActions.MockupsTarget, cancellationToken).ConfigureAwait(true)
            : tab.Key.EndsWith('/') ? await BoardAsync(browser, session, new PreviewBoardBody(SessionId.Parse(session), tab.Key.TrimEnd('/'), Open: true), null, cancellationToken).ConfigureAwait(true)
            : await PageAsync(browser, session, tab.Key, cancellationToken).ConfigureAwait(true);
        if (why is not null && Page.IsOpen)
        {
            Page.Tell(why);
        }

        return why;
    }

    /// <summary>
    /// The owner closed a tab: it leaves the strip, and stays out of it after a restart until a later turn opens its page again. No file is
    /// touched. Closing the shown tab shows its neighbour. UI thread.
    /// </summary>
    public async Task CloseAsync(PreviewTab tab, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (_session is not { } session)
        {
            return;
        }

        Chat chat = ChatOf(session);
        int at = Items.IndexOf(tab);
        _memory.Close(session, tab.Key, Math.Max(chat.Seen, chat.StampOf(tab.Key)));
        PreviewTab? next = tab.IsCurrent && Page.IsOpen && at >= 0 && Items.Count > 1 ? Items[at + 1 < Items.Count ? at + 1 : at - 1] : null;
        Rebuild();
        if (next is not null)
        {
            _ = await OpenAsync(next, cancellationToken).ConfigureAwait(true);
        }
    }

    /// <summary>A page began in the pane, the model's or the owner's: its chat's strip shows, with it marked; it has a tab, closed before or not.</summary>
    internal void Shown(string session, string origin, string key)
    {
        _session = session;
        Chat chat = ChatOf(session);
        chat.Server = (origin, key);
        if (PreviewTabOpens.KeyOf(Page) is { } shown)
        {
            chat.Add(shown, 0);
            _memory.Reopen(session, shown);
        }

        Rebuild();
    }

    /// <summary>
    /// An action of the model is about to run: when the owner turned this chat's pane to another tab since the model last opened a page,
    /// that page is loaded again first, at the address it had, and the words for the answer are returned; null when nothing was loaded.
    /// Opening, and showing a mockup, choose their own page. UI thread.
    /// </summary>
    internal async Task<string?> RestoreAsync(IPreviewBrowser browser, PreviewRequestBody request, CancellationToken cancellationToken)
    {
        string session = request.SessionId.ToString();
        if (request.Action is PreviewActions.Open or PreviewActions.Mockup || !ChatOf(session).Model.HasValue
            || !Page.IsOpen || !string.Equals(Page.SessionId, session, StringComparison.Ordinal))
        {
            return null;
        }

        Opened model = ChatOf(session).Model!.Value;
        if (Page.Address == model.Address || Page.ReturnTo?.Address == model.Address)
        {
            return null;
        }

        await _desk.LeaveBoardAsync().ConfigureAwait(true);
        _desk.Begin(session, model.Address, model.Origin, model.Key, model.Name, model.Board, null);
        _ = await browser.LoadAsync(model.Address, cancellationToken).ConfigureAwait(true);
        return SwitchedNote(model.Board is { IsMockups: true } ? "the mockup board" : model.Board?.Heading ?? model.Name);
    }

    /// <summary>An action of the model ended: a page it opened, or the board a mockup was shown on, is the page its next actions act on.</summary>
    internal void Acted(PreviewRequestBody request, PreviewAnswerBody answer)
    {
        string session = request.SessionId.ToString();
        if (request.Action is PreviewActions.Open or PreviewActions.Mockup && answer.Refusal is null && string.Equals(Page.SessionId, session, StringComparison.Ordinal)
            && Page.Address is { } address && Page.Origin is { } origin && Page.Key is { } key)
        {
            ChatOf(session).Model = new Opened(address, origin, key, Page.Name, Page.Board);
        }
    }

    /// <summary>The answer with <paramref name="note"/> first in what the model reads.</summary>
    internal static PreviewAnswerBody Noted(PreviewAnswerBody answer, string note) =>
        answer.Refusal is { } refusal
            ? answer with { Refusal = note + "\n" + refusal }
            : answer with { Text = string.IsNullOrEmpty(answer.Text) ? note : note + "\n" + answer.Text };

    private async Task<string?> BoardAsync(IPreviewBrowser browser, string session, PreviewBoardBody asked, string? name, CancellationToken cancellationToken)
    {
        if (_desk.Connection is not { } connection)
        {
            return PreviewWords.NoPane;
        }

        PreviewBoardResultBody answer;
        try
        {
            answer = await connection.CallAsync<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, asked, cancellationToken).ConfigureAwait(true);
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

        await _desk.LeaveBoardAsync().ConfigureAwait(true);
        _desk.Begin(session, address, origin, key, name ?? answer.Folder + "/", new PreviewBoard(answer.Folder, address), null);
        return await browser.LoadAsync(address, cancellationToken).ConfigureAwait(true) is { } failed ? PreviewWords.NotLoaded(failed) : null;
    }

    /// <summary>
    /// A page of the chat's folder at the chat's file server, as the Host serves an <c>open</c> of it: the server this run already saw for
    /// the chat, else the one its board of mockups is on. A file that is gone loads as the server's "not found".
    /// </summary>
    private async Task<string?> PageAsync(IPreviewBrowser browser, string session, string path, CancellationToken cancellationToken)
    {
        if (PreviewTabOpens.FileOf(path) is not WorkspacePath file)
        {
            return PreviewWords.NoPane;
        }

        Chat chat = ChatOf(session);
        if (chat.Server is null && chat.Mockups > 0 && _desk.Connection is { } connection)
        {
            try
            {
                PreviewBoardResultBody board = await connection.CallAsync<PreviewBoardBody, PreviewBoardResultBody>(PreviewMethods.Board, new PreviewBoardBody(SessionId.Parse(session), Open: true, Mockups: true), cancellationToken).ConfigureAwait(true);
                chat.Server = board is { Origin: { } origin, Key: { } key } ? (origin, key) : ((string, string)?)null;
            }
            catch (Exception unknown) when (unknown is HostCallException or IOException or ObjectDisposedException)
            {
                // No server is known: the words below say what to do.
            }
        }

        if (chat.Server is not { } server)
        {
            return NeedsTheModel(path);
        }

        var address = new Uri(server.Origin + "/" + string.Join('/', file.Components.Select(Uri.EscapeDataString)));
        await _desk.LeaveBoardAsync().ConfigureAwait(true);
        _desk.Begin(session, address, server.Origin, server.Key, path, null, null);
        return await browser.LoadAsync(address, cancellationToken).ConfigureAwait(true) is { } failed ? PreviewWords.NotLoaded(failed) : null;
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(PreviewPage.IsOpen):
                Mark();
                break;
            case nameof(PreviewPage.Heading) when Page is { Board: null, ReturnTo: null, SessionId: { } session } && !string.Equals(Page.Heading, Page.Name, StringComparison.Ordinal)
                && PreviewTabOpens.KeyOf(Page) is { } key && PreviewTabOpens.Plain(Page.Heading) is { Length: > 0 } title:
                _memory.Title(session, key, title);
                if (string.Equals(session, _session, StringComparison.Ordinal) && Items.FirstOrDefault(tab => string.Equals(tab.Key, key, StringComparison.Ordinal)) is { } titled)
                {
                    titled.Title = title;
                }

                break;
            case nameof(PreviewPage.Selected) or nameof(PreviewPage.Zoom) when Page.Board is { IsMockups: true, State: { } state } && Page.SessionId is { } board:
                ChatOf(board).Mockups = Math.Max(ChatOf(board).Mockups, state.Frames.Count);
                if (Items.FirstOrDefault(static tab => tab.IsMockups) is { } mockups)
                {
                    mockups.Count = ChatOf(board).Mockups;
                }

                break;
        }
    }

    /// <summary>The strip again, from what is known of the chat now: the tabs that stay are the same objects, so the view keeps its place.</summary>
    private void Rebuild()
    {
        if (_session is not { } session)
        {
            Items.Clear();
            HasStrip = false;
            return;
        }

        Chat chat = ChatOf(session);
        List<string> keys = [.. chat.Keys.Where(key => !(_memory.ClosedAt(session, key) is { } closed && chat.StampOf(key) <= closed))];
        if (chat.Mockups > 0 && !keys.Contains(PreviewTabOpens.MockupsKey) && _memory.ClosedAt(session, PreviewTabOpens.MockupsKey) is null)
        {
            keys.Add(PreviewTabOpens.MockupsKey);
        }

        // The board of mockups leads: it gathers what would otherwise be many tabs.
        keys = [.. keys.OrderBy(static key => string.Equals(key, PreviewTabOpens.MockupsKey, StringComparison.Ordinal) ? 0 : 1)];
        for (int index = Items.Count - 1; index >= 0; index--)
        {
            if (!keys.Contains(Items[index].Key))
            {
                Items.RemoveAt(index);
            }
        }

        for (int index = 0; index < keys.Count; index++)
        {
            string key = keys[index];
            int found = IndexOf(key);
            PreviewTab tab = found >= 0 ? Items[found] : new PreviewTab(key);
            if (found < 0)
            {
                Items.Insert(index, tab);
            }
            else if (found != index)
            {
                Items.Move(found, index);
            }

            tab.Title = tab.IsMockups ? "Mockups" : _memory.TitleOf(session, key) ?? PreviewTabOpens.NameOf(key);
            tab.Count = tab.IsMockups ? chat.Mockups : 0;
        }

        Mark();
        HasStrip = Items.Count >= 2;
    }

    private void Mark()
    {
        string? shown = Page.IsOpen && string.Equals(Page.SessionId, _session, StringComparison.Ordinal) ? PreviewTabOpens.KeyOf(Page) : null;
        foreach (PreviewTab tab in Items)
        {
            tab.IsCurrent = string.Equals(tab.Key, shown, StringComparison.Ordinal);
        }
    }

    private int IndexOf(string key)
    {
        for (int index = 0; index < Items.Count; index++)
        {
            if (string.Equals(Items[index].Key, key, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private Chat ChatOf(string session)
    {
        if (!_chats.TryGetValue(session, out Chat? chat))
        {
            chat = new Chat();
            _chats[session] = chat;
        }

        return chat;
    }

    /// <summary>A page the model opened, enough to load it again.</summary>
    private readonly record struct Opened(Uri Address, string Origin, string Key, string Name, PreviewBoard? Board);

    /// <summary>What is known of one chat's strip in this run.</summary>
    private sealed class Chat
    {
        private readonly Dictionary<string, long> _stamps = new(StringComparer.Ordinal);

        /// <summary>Its keys in the order first shown.</summary>
        public List<string> Keys { get; } = [];

        /// <summary>The highest turn read of it.</summary>
        public long Seen { get; set; }

        /// <summary>How many mockups it is known to have.</summary>
        public int Mockups { get; set; }

        /// <summary>Its file server's origin and key, from the last page it showed in this run.</summary>
        public (string Origin, string Key)? Server { get; set; }

        /// <summary>The page the model last opened in this run.</summary>
        public Opened? Model { get; set; }

        public void Add(string key, long stamp)
        {
            if (!_stamps.TryGetValue(key, out long had))
            {
                Keys.Add(key);
                had = 0;
            }

            _stamps[key] = Math.Max(had, stamp);
        }

        public long StampOf(string key) => _stamps.TryGetValue(key, out long stamp) ? stamp : 0;
    }
}
