using System.Threading.Channels;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Desktop.Tests.TaskPane;

/// <summary>
/// The session panel's Outputs (row D-P8-118): the first six rows and Show more, a file's folder only when its name repeats, a plain glyph
/// for each kind, the list read again when the session's stream records a call's end or an answer, a file the Host would not open said in
/// one quiet line, a drawing's text read by its id, and Show in folder and Copy path never naming a path outside the session's folder.
/// </summary>
public sealed class OutputListTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000c");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Six_rows_show_until_Show_more_opens_the_rest_in_place_and_Show_less_closes_them()
    {
        OutputList list = List(static (_, _) => Task.FromResult(new OutputsBody([])));

        list.Show(new OutputsBody([.. Enumerable.Range(1, 8).Select(static n => File("f" + n + ".txt"))]));

        Assert.True(list.HasOutputs);
        Assert.Equal(6, list.Rows.Count);
        Assert.Equal(("f1.txt", "f6.txt"), (list.Rows[0].Name, list.Rows[^1].Name));
        Assert.Equal((true, "Show more", "Outputs, 8 items"), (list.HasMore, list.MoreLabel, list.AccessibleName));
        list.ToggleMore();
        Assert.Equal(8, list.Rows.Count);
        Assert.Equal("Show less", list.MoreLabel);
        list.ToggleMore();
        Assert.Equal(6, list.Rows.Count);
    }

    [Fact]
    public void A_short_list_offers_no_more_and_an_empty_one_hides_the_section()
    {
        OutputList list = List(static (_, _) => Task.FromResult(new OutputsBody([])));

        list.Show(new OutputsBody([File("a.txt")]));
        Assert.Equal((true, false, "Outputs, 1 item"), (list.HasOutputs, list.HasMore, list.AccessibleName));
        list.Show(new OutputsBody([]));
        Assert.False(list.HasOutputs);
        Assert.Empty(list.Rows);
    }

    [Fact]
    public void A_files_folder_shows_only_when_its_name_repeats_and_each_kind_has_its_plain_glyph()
    {
        OutputList list = List(static (_, _) => Task.FromResult(new OutputsBody([])));

        list.Show(new OutputsBody([
            File("site/index.html"),
            File("docs/v2/index.html"),
            File("index.html"),
            File("src/app.cs"),
            File("logo.svg"),
            new OutputBody(OutputKinds.Picture, "1.1.p0", "Sales", Digest: Sha256Digest.Compute([1]), Width: 4, Height: 3, MediaType: "image/png"),
            new OutputBody(OutputKinds.Drawing, "1.1.d1", "Drawing 1"),
        ]));
        list.ToggleMore();

        Assert.Equal("  site|  docs/v2|  this folder||||", string.Join('|', list.Rows.Select(static row => row.FolderShown)));
        Assert.Equal(
            string.Join('|', OutputRow.PageGlyph, OutputRow.PageGlyph, OutputRow.PageGlyph, OutputRow.CodeGlyph, OutputRow.PictureGlyph, OutputRow.PictureGlyph, OutputRow.PictureGlyph),
            string.Join('|', list.Rows.Select(static row => row.Glyph)));
        Assert.Equal("File index.html, in docs/v2", list.Rows[1].AccessibleName);
        Assert.Equal(("Picture Sales", true, false), (list.Rows[5].AccessibleName, list.Rows[5].IsPicture, list.Rows[5].IsDrawing));
        Assert.Equal(("Drawing Drawing 1", true), (list.Rows[6].AccessibleName, list.Rows[6].IsDrawing));
    }

    [Fact]
    public async Task The_list_is_read_at_once_and_again_when_its_session_records_a_calls_end()
    {
        var reads = Channel.CreateUnbounded<int>();
        int count = 0;
        OutputList list = List((_, _) =>
        {
            reads.Writer.TryWrite(Interlocked.Increment(ref count));
            return Task.FromResult(new OutputsBody([File("a.txt")]));
        });
        using var life = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        Task running = list.RunAsync(life.Token);

        Assert.Equal(1, await reads.Reader.ReadAsync(Ct));
        list.OnEvent(Event(StreamId.ForSession(Session).ToString(), EventTypes.OpSucceeded));
        Assert.Equal(2, await reads.Reader.ReadAsync(Ct));
        Assert.Equal("a.txt", Assert.Single(list.Rows).Name);
        await life.CancelAsync();
        await running;

        Assert.True(OutputList.IsOutputEvent(EventTypes.TurnModelResponded));
        Assert.True(OutputList.IsOutputEvent(EventTypes.TurnEnded));
        Assert.False(OutputList.IsOutputEvent(EventTypes.OpStarted));
        Assert.False(OutputList.IsOutputEvent("todo.updated"));
    }

    [Fact]
    public async Task A_file_the_Host_will_not_open_is_said_in_one_quiet_line_and_an_open_that_works_clears_it()
    {
        var opened = new List<string>();
        OutputList list = new(
            static (_, _) => Task.FromResult(new OutputsBody([])),
            (body, _) =>
            {
                opened.Add(body.Path);
                return Task.FromResult(string.Equals(body.Path, "gone.txt", StringComparison.Ordinal) ? new OutputOpenResultBody(false, "This file is no longer in the chat's folder.") : new OutputOpenResultBody(true));
            },
            new InlineUi(),
            Session);
        list.Show(new OutputsBody([File("gone.txt"), File("page.html")]));

        Assert.False(await list.OpenAsync(list.Rows[0], Ct));
        Assert.Equal("This file is no longer in the chat's folder.", list.Note);
        Assert.True(await list.OpenAsync(list.Rows[1], Ct));
        Assert.Equal(string.Empty, list.Note);
        Assert.Equal("gone.txt|page.html", string.Join('|', opened));
    }

    [Fact]
    public async Task A_drawings_text_is_read_by_its_id()
    {
        OutputList list = List(static (body, _) => Task.FromResult(new OutputsBody([
            new OutputBody(OutputKinds.Drawing, "1.1.d2", "Drawing 2", Svg: string.Equals(body.Drawing, "1.1.d2", StringComparison.Ordinal) ? "<svg/>" : null),
            new OutputBody(OutputKinds.Drawing, "1.1.d1", "Drawing 1"),
        ])));
        list.Show(await ReadOnce(list));

        Assert.Equal("<svg/>", await list.DrawingAsync(list.Rows[0], Ct));
        Assert.Null(await list.DrawingAsync(list.Rows[1], Ct));
    }

    [Theory]
    [InlineData("out/a.txt", @"C:\Work\chat\out\a.txt")]
    [InlineData("a.txt", @"C:\Work\chat\a.txt")]
    [InlineData("../secret.txt", null)]
    [InlineData("out/../../secret.txt", null)]
    [InlineData(@"C:\Windows\win.ini", null)]
    [InlineData(@"\Windows\win.ini", null)]
    [InlineData("", null)]
    public void Show_in_folder_and_Copy_path_name_only_a_path_inside_the_sessions_folder(string path, string? expected)
    {
        Assert.Equal(expected, OutputRow.FullPathIn(@"C:\Work\chat", path));
        Assert.Null(OutputRow.FullPathIn(null, path));
    }

    private static async Task<OutputsBody> ReadOnce(OutputList list)
    {
        await list.ReadAsync(Ct);
        return new OutputsBody([.. list.Rows.Select(static row => row.Body)]);
    }

    private static OutputList List(Func<OutputsReadBody, CancellationToken, Task<OutputsBody>> read) =>
        new(read, static (_, _) => Task.FromResult(new OutputOpenResultBody(true)), new InlineUi(), Session);

    private static OutputBody File(string path) =>
        new(OutputKinds.File, path, path[(path.LastIndexOf('/') + 1)..], path);

    private static Envelope Event(string stream, string type) =>
        new(EnvelopeKind.Event, 0, UiMethods.JournalEvent, IpcBody.Encode(new JournalEventBody(1, stream, 1, type, 1, DateTimeOffset.UnixEpoch, IpcBody.Encode(new EmptyBody()))));
}
