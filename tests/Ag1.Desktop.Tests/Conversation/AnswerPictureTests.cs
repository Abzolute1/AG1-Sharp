using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Text;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The pictures a model shows (images out of 2026-12-05, rows D-P8-110 to D-P8-112): a Markdown image stands where the answer names it,
/// as a block of its own; while the answer arrives it is its caption's placeholder, and once it is recorded it is the picture the Host
/// kept, found by the address as written, or the one sentence that says why not; a web address is its link and never loaded; a model's
/// own images follow the answer's text; an MCP tool's image content is shown with its call. The Host's turns are test data.
/// </summary>
public sealed class AnswerPictureTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000c");
    private static readonly TurnId First = TurnId.Parse("trn_0000000000000000000000000000000c");
    private static readonly Sha256Digest Chart = Sha256Digest.Compute("chart"u8);
    private static readonly Sha256Digest Drawing = Sha256Digest.Compute("drawing"u8);
    private static readonly Sha256Digest Made = Sha256Digest.Compute("made"u8);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_picture_in_a_paragraph_is_a_block_of_its_own_between_the_words_before_and_after_it()
    {
        IReadOnlyList<MarkdownBlock> blocks = MarkdownParser.Parse("The chart: ![Sales by month](out/chart.png \"Sales\") shows growth.\n\n![](<my plot.svg>)");

        Assert.Equal([MarkdownBlockKind.Paragraph, MarkdownBlockKind.Image, MarkdownBlockKind.Paragraph, MarkdownBlockKind.Image], blocks.Select(static block => block.Kind));
        Assert.Equal(("The chart:", "Sales by month", "shows growth."), (blocks[0].PlainText, blocks[1].PlainText, blocks[2].PlainText));
        Assert.Equal(new MarkdownRun("Sales by month", Target: "out/chart.png", Image: true), Assert.Single(blocks[1].Runs));
        Assert.Equal(("my plot.svg", true), (blocks[3].Runs[0].Target, blocks[3].Runs[0].Image));
    }

    [Fact]
    public void A_data_address_is_read_whole_and_found_under_the_key_the_Host_keeps_it_by()
    {
        string data = "data:image/png;base64," + Convert.ToBase64String(new byte[3000]);

        MarkdownBlock block = Assert.Single(MarkdownParser.Parse($"![dot]({data})"));

        Assert.Equal((MarkdownBlockKind.Image, data), (block.Kind, block.Runs[0].Target));
        var shelf = new PictureShelf([new ConversationImageBody(AnswerPictures.Key(data), Chart, 10, 10, "image/png")], reader: null);
        Assert.Equal(Chart, shelf.Find("dot", data).Image?.Digest);
    }

    [Fact]
    public void A_picture_waits_while_the_answer_arrives_and_once_recorded_is_kept_or_says_why_not()
    {
        var shelf = new PictureShelf(
            [
                new ConversationImageBody("out/chart.png", Chart, 1200, 900, "image/png"),
                new ConversationImageBody("d.svg", Drawing, MediaType: "image/svg+xml"),
                new ConversationImageBody("none.png", Problem: AnswerPictureWords.Missing),
            ],
            reader: null);

        AnswerPicture waiting = PictureShelf.Arriving.Find("Sales", "out/chart.png");
        AnswerPicture kept = shelf.Find("Sales", "./out\\CHART.png");
        AnswerPicture drawing = shelf.Find(string.Empty, "d.svg");

        Assert.True(waiting.Waiting);
        Assert.Equal(("Sales", null), (waiting.Name, waiting.Problem));
        Assert.Equal((Chart, false, (640.0, 480.0)), (kept.Image?.Digest, kept.Drawing, kept.Box));
        Assert.Equal((Drawing, true, "d.svg"), (drawing.Image?.Digest, drawing.Drawing, drawing.Name));
        Assert.Equal(AnswerPictureWords.Missing, shelf.Find("old", "none.png").Problem);
        Assert.Equal(AnswerPictureWords.NotKept, shelf.Find("x", "never.png").Problem);
        AnswerPicture web = shelf.Find("logo", "https://e.example/l.png");
        Assert.Equal((true, AnswerPictureWords.Web, null), (web.IsWeb, web.Problem, web.Image));
        Assert.False(PictureShelf.Arriving.Final);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_picture_is_a_complete_answer_even_without_a_caption(bool failed)
    {
        ConversationImageBody image = failed
            ? new("model-image:1", Problem: AnswerPictureWords.NotImage)
            : new("model-image:1", Made, 512, 512, "image/png");
        ConversationTurnBody turn = new(First, 10, "Create an image of a cow with cloud wings", false,
            [new ConversationAnswerBody(1, string.Empty, false, string.Empty, false, [], StopReason.EndTurn, 10, 0, 100, Images: [image])],
            TurnOutcome.EndTurn, 12, 2_000);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script.Answer(UiMethods.ConversationRead, new ConversationBody([turn], More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);

        AnswerBlock answer = ui.Read(() => conversation.Transcript.Blocks.OfType<AnswerBlock>().Single());
        AnswerPicture visible = Assert.Single(answer.Pictures.ModelImages);
        Assert.Equal(image.Digest, visible.Image?.Digest);
        Assert.Equal(image.Problem, visible.Problem);
        Assert.False(answer.HasActions);
        Assert.Empty(answer.CopyText);
    }

    [Fact]
    public async Task A_recorded_answer_shows_the_pictures_the_Host_kept_its_models_own_after_its_text_and_an_MCP_calls_with_its_call()
    {
        ConversationTurnBody turn = new(
            First,
            Seq: 10,
            "Plot it.",
            PromptTruncated: false,
            [
                new ConversationAnswerBody(1, string.Empty, false, string.Empty, false, ["mcp__plots__draw"], StopReason.ToolUse, 10, 10, 100,
                [
                    new ConversationCallBody(
                        "c1", "mcp__plots__draw", "sales", """{"series":"sales"}""", CallOutcomes.Done, Level: CallLevels.Complete,
                        Images: [new ConversationImageBody("mcp-image:1", Chart, 300, 200, "image/png"), new ConversationImageBody("mcp-image:2", Problem: AnswerPictureWords.NotImage)]),
                ]),
                new ConversationAnswerBody(2, "Here: ![Sales](out/chart.png)", false, string.Empty, false, [], StopReason.EndTurn, 10, 10, 100,
                    Images: [new ConversationImageBody("out/chart.png", Chart, 40, 30, "image/png"), new ConversationImageBody("model-image:1", Made, 7, 7, "image/png")]),
            ],
            TurnOutcome.EndTurn,
            12,
            2_000);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script.Answer(UiMethods.ConversationRead, new ConversationBody([turn], More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);

        AnswerBlock answer = ui.Read(() => conversation.Transcript.Blocks.OfType<AnswerBlock>().Single());
        WorkRow call = ui.Read(() => conversation.Transcript.Blocks.OfType<WorkBlock>().SelectMany(static block => block.Rows).Single());

        Assert.True(answer.Pictures.Final);
        Assert.Equal((Chart, 40, 30), (answer.Pictures.Find("Sales", "out/chart.png").Image?.Digest, answer.Pictures.Find("Sales", "out/chart.png").Image?.Width, answer.Pictures.Find("Sales", "out/chart.png").Image?.Height));
        Assert.Equal(("Picture 1", Made), (Assert.Single(answer.Pictures.ModelImages).Name, answer.Pictures.ModelImages[0].Image?.Digest));
        Assert.Equal(2, call.Pictures.Count);
        Assert.Equal(("Picture 1", Chart, null), (call.Pictures[0].Name, call.Pictures[0].Image?.Digest, call.Pictures[0].Problem));
        Assert.Equal(("Picture 2", AnswerPictureWords.NotImage), (call.Pictures[1].Name, call.Pictures[1].Problem));
    }
}
