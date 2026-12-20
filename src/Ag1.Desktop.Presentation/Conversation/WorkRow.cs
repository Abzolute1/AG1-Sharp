using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// One call in the work list (Session-v11; the owner's step list of 2026-12-03): one plain sentence in one muted colour, its state
/// in a word at the end when it did not simply do its work, and while it runs a quiet ring and the time it has run. A small chevron
/// opens its detail in place: a file's diff, a command as it was given, a search's pattern, the pages a web call read, and why it
/// did not finish; for a command, a search or a read, what it gave as well, read from the Host when the row is opened
/// (<c>conversation.result</c>): the end of the output and how it ended, the hits by file and line, the lines read. Every word is the
/// Host's or the model's, shown as text and never acted on.
/// </summary>
public sealed partial class WorkRow : ObservableObject
{
    /// <summary>How many lines of a diff show before the reader asks for more.</summary>
    public const int FirstLines = 12;

    /// <summary>How many lines of what a step gave show before the reader asks for more; the rest scroll inside the row.</summary>
    public const int FirstResultLines = 20;

    /// <summary>How many sites' marks a web step's line shows before <c>+N</c>.</summary>
    public const int MarksShown = 3;

    private bool _allLines;
    private bool _allResult;
    private bool _tail;
    private CallKey? _call;
    private CallResults? _results;
    private string _tool = string.Empty;
    private IReadOnlyList<SourceItem> _pages = [];
    private IReadOnlyList<WorkResultLine> _result = [];

    internal WorkRow(string automationId)
    {
        AutomationId = automationId;
    }

    /// <summary>What the call did, or does, as a sentence: "Read NOTES.md", "Ran the tests".</summary>
    [ObservableProperty]
    public partial string Text { get; private set; } = string.Empty;

    /// <summary>Its state in a word when it did not simply do its work ("Failed", "Not allowed"); empty otherwise.</summary>
    [ObservableProperty]
    public partial string State { get; private set; } = string.Empty;

    /// <summary>Whether it is still running.</summary>
    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    /// <summary>When the desktop first saw it running; the row counts its time from here. Null once it ended.</summary>
    [ObservableProperty]
    public partial DateTimeOffset? Since { get; private set; }

    /// <summary>What its detail is: a diff, code, pages or words.</summary>
    [ObservableProperty]
    public partial WorkDetailKind DetailKind { get; private set; }

    /// <summary>The command, pattern or arguments its detail shows in the code font; empty for a diff.</summary>
    [ObservableProperty]
    public partial string Code { get; private set; } = string.Empty;

    /// <summary>What its detail says in words: why it did not finish, what a search covered; empty when nothing.</summary>
    [ObservableProperty]
    public partial string Note { get; private set; } = string.Empty;

    /// <summary>The diff lines shown now; the first few until the reader asks for the rest.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DiffLine> Lines { get; private set; } = [];

    /// <summary>What the button under a diff says ("Show 13 more lines"); empty when every line shows.</summary>
    [ObservableProperty]
    public partial string More { get; private set; } = string.Empty;

    /// <summary>The web pages a web call drew on.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SourceItem> Sources { get; private set; } = [];

    /// <summary>
    /// The sites of a web step, for the small stack of round marks on its line (2026-12-03): while it runs, each site as the Host says it
    /// is contacted; once it ended, its pages' sites; one mark a site, its icon once it arrived. Empty for any other step.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<SiteMark> Marks { get; private set; } = [];

    /// <summary>How many more sites there are than the stack shows, as <c>+N</c>; empty when the stack shows them all.</summary>
    [ObservableProperty]
    public partial string MarksMore { get; private set; } = string.Empty;

    /// <summary>Whether its detail shows.</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; private set; }

    /// <summary>Whether it is behind its group's "N more", in a long run of rows of one kind the reader has not shown whole.</summary>
    [ObservableProperty]
    public partial bool IsFolded { get; internal set; }

    /// <summary>The automation id of the row: <c>conversation.call.{turn}.{call}</c>.</summary>
    [ObservableProperty]
    public partial string AutomationId { get; private set; } = string.Empty;

    /// <summary>What a screen reader says for it: the sentence and, when it did not simply succeed, its state.</summary>
    [ObservableProperty]
    public partial string AutomationName { get; private set; } = string.Empty;

    /// <summary>The file an edit or a write changed, for the Changes panel's Review to find it; empty for any other call.</summary>
    public string ChangedPath { get; private set; } = string.Empty;

    /// <summary>Where it stands with what its step gave.</summary>
    [ObservableProperty]
    public partial WorkResultState ResultState { get; private set; }

    /// <summary>How the step ended or what it found, in words ("Finished", "Failed, exit code 1", "3 matches in 2 files"); while it is read, saying so.</summary>
    [ObservableProperty]
    public partial string ResultHeading { get; private set; } = string.Empty;

    /// <summary>The lines of what it gave that show now: the first few, or for output its last few, until the reader asks for the rest.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<WorkResultLine> ResultLines { get; private set; } = [];

    /// <summary>What the button under them says ("Show 34 earlier lines", "Show fewer lines"); empty when every line shows.</summary>
    [ObservableProperty]
    public partial string ResultMore { get; private set; } = string.Empty;

    /// <summary>What else to know of it, or why it could not be read; empty for nothing.</summary>
    [ObservableProperty]
    public partial string ResultNote { get; private set; } = string.Empty;

    /// <summary>
    /// The pictures its step's result holds, shown under the row as an answer's pictures are (images out of 2026-12-05, D-P8-111): an
    /// MCP tool's image content, which the Host kept.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<AnswerPicture> Pictures { get; private set; } = [];

    /// <summary>Where the row reads what its step gave, and its sites' icons; none in a transcript with no connection.</summary>
    internal CallResults? Results
    {
        get => _results;
        set
        {
            if (ReferenceEquals(value, _results))
            {
                return;
            }

            if (_results?.Sites is { } before)
            {
                before.Changed -= OnSites;
            }

            _results = value;
            if (_results?.Sites is { } after)
            {
                after.Changed += OnSites;
            }

            Mark();
        }
    }

    /// <summary>The read of what its step gave, while one is on its way; done otherwise.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    /// <summary>Opens the row's detail, as the Changes panel's Review does.</summary>
    public void Open()
    {
        IsExpanded = true;
        ReadResult();
    }

    /// <summary>Every line of its diff.</summary>
    public IReadOnlyList<DiffLine> AllLines { get; private set; } = [];

    /// <summary>The reader opens or closes the row's detail; opening it reads what its step gave, once.</summary>
    public void Toggle()
    {
        IsExpanded = !IsExpanded;
        ReadResult();
    }

    /// <summary>The reader shows every line of what the step gave, or the first few again.</summary>
    public void ToggleResultLines()
    {
        _allResult = !_allResult;
        RefreshResult();
    }

    /// <summary>The reader shows the rest of a diff, or its first lines again.</summary>
    public void ToggleLines()
    {
        _allLines = !_allLines;
        Refresh();
    }

    /// <summary>The time it has run at <paramref name="now"/>, on a clock (<c>0:12</c>); empty once it ended.</summary>
    public string Elapsed(DateTimeOffset now) => Since is { } since && IsRunning ? WorkWords.Clock(now - since) : string.Empty;

    /// <summary>The row as the Host recorded the call, made by the answer to request <paramref name="request"/>.</summary>
    internal void Show(ToolCallItem call, DateTimeOffset now, int request = 0)
    {
        AutomationId = call.AutomationId;
        ChangedPath = call is { Tool: "edit" or "write", Outcome: Ag1.Contracts.Ipc.CallOutcomes.Done }
            ? (WorkWords.Argument(call.Arguments, "path") ?? call.Summary).Replace('\\', '/')
            : string.Empty;
        Text = WorkWords.Sentence(call);
        State = WorkWords.State(call);
        Running(call.IsRunning, now);
        (WorkDetailKind kind, string code, string note, IReadOnlyList<DiffLine> lines) = WorkDetails.Of(call);
        DetailKind = kind;
        Code = code;
        Note = note;
        (_tool, _pages) = (call.Tool, call.SourceItems);
        Mark();
        if (!AllLines.SequenceEqual(lines))
        {
            AllLines = lines;
            Refresh();
        }

        AutomationName = State.Length > 0 ? Text + ". " + State : Text;
        IReadOnlyList<AnswerPicture> pictures = call.Images is { Count: > 0 } images ? new PictureShelf(images, _results?.Images).Numbered("mcp-image:") : [];
        if (!Pictures.SequenceEqual(pictures))
        {
            Pictures = pictures;
        }

        Keyed(call, request);
    }

    /// <summary>The row as the stream reports the call, before the Host's words arrive.</summary>
    internal void Show(LiveToolItem call, DateTimeOffset now)
    {
        // The model's own words for a command, when the Host passed them on; the command itself is in the opened row.
        Text = WorkWords.Described(call.Description) ?? WorkWords.Sentence(call.Tool, call.Summary, string.Empty, call.IsRunning);
        State = call.IsProblem ? "Failed" : string.Empty;
        Running(call.IsRunning, now);
        DetailKind = WorkDetailKind.Code;
        Code = call.Summary;
        Note = call.IsRunning ? string.Empty : "The details arrive when the step is recorded.";
        (_tool, _pages) = (call.Tool, call.SourceItems);
        Mark();
        AutomationName = State.Length > 0 ? Text + ". " + State : Text;
    }

    /// <summary>
    /// The web step's sites and pages with what is known of their icons: while it runs, the sites the Host says it contacts; once it
    /// ended, its pages' sites, each once. A site's icon is asked for the first time it shows; until it arrives, the site's letter.
    /// </summary>
    private void Mark()
    {
        bool web = Domain.Policy.AccessLevels.IsWebTool(_tool);
        SiteMarks? sites = _results?.Sites;
        Sources = sites is null ? _pages : [.. _pages.Select(page => page.HasIcon ? page : sites.Site(page.Address, page.Title, page.Host))];
        IReadOnlyList<SiteMark> marks = !web ? []
            : IsRunning && sites is not null ? [.. sites.Live.Select(live => new SiteMark(sites.Site("https://" + live.Host + "/", live.Host, live.Host), live.State))]
            : [.. Sources.DistinctBy(static page => page.ShownHost, StringComparer.OrdinalIgnoreCase).Select(static page => new SiteMark(page, Ag1.Contracts.Ipc.WebSiteStates.Read))];
        if (!marks.SequenceEqual(Marks))
        {
            Marks = marks;
        }

        MarksMore = marks.Count > MarksShown ? string.Create(CultureInfo.CurrentCulture, $"+{marks.Count - MarksShown}") : string.Empty;
    }

    private void OnSites(object? sender, EventArgs args) => Mark();

    /// <summary>Shows what the step gave, when it is still the row's step.</summary>
    internal void Took(CallKey call, WorkResult result)
    {
        if (call != _call)
        {
            return;
        }

        (_result, _tail, _allResult) = (result.Lines, result.Tail, false);
        ResultHeading = result.Heading;
        ResultNote = result.Note;
        ResultState = WorkResultState.Shown;
        RefreshResult();
    }

    /// <summary>Says why what the step gave could not be read; opening the row again reads again.</summary>
    internal void Missed(CallKey call, string why)
    {
        if (call == _call)
        {
            ResultState = WorkResultState.Failed;
            ResultHeading = string.Empty;
            ResultNote = why;
        }
    }

    /// <summary>
    /// Names the step the row's result is read from: a command, a search or a read that ended with something to show, named by its turn,
    /// its request and its id. Another step, or one that has not ended, has no result yet; an open row reads it as soon as it has.
    /// </summary>
    private void Keyed(ToolCallItem call, int request)
    {
        bool readable = WorkResults.Reads(call.Tool) && request > 0 && call.Outcome is Ag1.Contracts.Ipc.CallOutcomes.Done or Ag1.Contracts.Ipc.CallOutcomes.Failed;
        CallKey? key = readable ? new CallKey(call.TurnId, call.CallId, request, call.Tool) : null;
        if (key == _call)
        {
            return;
        }

        _call = key;
        (_result, ResultLines, ResultHeading, ResultMore, ResultNote, ResultState) = ([], [], string.Empty, string.Empty, string.Empty, WorkResultState.None);
        ReadResult();
    }

    private void ReadResult()
    {
        if (IsExpanded && Results is { } results && _call is { } call && ResultState is WorkResultState.None or WorkResultState.Failed)
        {
            ResultState = WorkResultState.Loading;
            ResultHeading = "Reading what it gave…";
            ResultNote = string.Empty;
            Reading = results.ReadAsync(this, call);
        }
    }

    private void RefreshResult()
    {
        int count = _result.Count;
        bool all = _allResult || count <= FirstResultLines + 2;
        ResultLines = all ? _result : _tail ? [.. _result.Skip(count - FirstResultLines)] : [.. _result.Take(FirstResultLines)];
        ResultMore = count <= FirstResultLines + 2 ? string.Empty
            : _allResult ? "Show fewer lines"
            : string.Create(CultureInfo.CurrentCulture, $"Show {count - FirstResultLines} {(_tail ? "earlier" : "more")} lines");
    }

    private void Running(bool running, DateTimeOffset now)
    {
        IsRunning = running;
        Since = running ? Since ?? now : null;
    }

    private void Refresh()
    {
        bool all = _allLines || AllLines.Count <= FirstLines + 2;
        Lines = all ? AllLines : [.. AllLines.Take(FirstLines)];
        More = AllLines.Count <= FirstLines + 2
            ? string.Empty
            : _allLines ? "Show fewer lines" : string.Create(CultureInfo.CurrentCulture, $"Show {AllLines.Count - FirstLines} more lines");
    }

    /// <summary>The call a row's result is read from: its turn, the request whose answer made it, its id, and its tool.</summary>
    internal sealed record CallKey(string TurnId, string CallId, int Request, string Tool);
}
