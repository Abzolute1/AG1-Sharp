using System.Text;
using Ag1.Contracts.Model;

namespace Ag1.Contracts.Tests.Model;

/// <summary>
/// The pictures an answer names (images out of 2026-12-05, row D-P8-110): Markdown images outside code, read with the desktop's address
/// rules; the key a data address is kept under; what is a web address; and the events that carry a kept picture and a model's own image.
/// </summary>
public sealed class AnswerPicturesTests
{
    [Fact]
    public void Each_Markdown_image_outside_code_is_found_with_its_caption_and_its_address_as_the_desktop_reads_it()
    {
        const string Answer = """
            Here is the chart: ![Sales by month](out/chart.png "Sales") and ![](<my plot.svg>).

            `![not this](code.png)` and

            ```markdown
            ![nor this](fenced.png)
            ```

            ![escaped\_name](a\_b.png) ![parens](fig(1).png) [a link](x.png) \![not an image](n.png)
            """;

        IReadOnlyList<(string Caption, string Target)> found = AnswerPictures.Find(Answer);

        Assert.Equal(
            [("Sales by month", "out/chart.png"), (string.Empty, "my plot.svg"), (@"escaped\_name", "a_b.png"), ("parens", "fig(1).png")],
            found);
    }

    [Fact]
    public void A_data_address_is_read_through_base64_alone_and_kept_under_its_digest()
    {
        string data = "data:image/png;base64," + Convert.ToBase64String(new byte[300]);
        string answer = $"![dot]({data}) then ![next](b.png)";

        IReadOnlyList<(string Caption, string Target)> found = AnswerPictures.Find(answer);

        Assert.Equal([("dot", data), ("next", "b.png")], found);
        Assert.True(AnswerPictures.IsData(data));
        Assert.Equal("data:" + Ag1.Domain.Primitives.Sha256Digest.Compute(Encoding.UTF8.GetBytes(data)), AnswerPictures.Key(data));
        Assert.Equal("b.png", AnswerPictures.Key("b.png"));

        // A data address is never read over another picture's brackets.
        Assert.Empty(AnswerPictures.Find("![a](data:image/png;base64,AAAA![b](data:image/png;base64,BBBB"));
    }

    [Theory]
    [InlineData("https://example.com/a.png", true)]
    [InlineData("http://example.com/a.png", true)]
    [InlineData("//example.com/a.png", true)]
    [InlineData("www.example.com/a.png", true)]
    [InlineData("ftp://example.com/a.png", true)]
    [InlineData("file:///C:/work/a.png", false)]
    [InlineData(@"C:\work\a.png", false)]
    [InlineData("out/a.png", false)]
    [InlineData("data:image/png;base64,AAAA", false)]
    public void Every_address_with_a_scheme_but_file_and_data_is_a_web_address_never_fetched(string target, bool web) =>
        Assert.Equal(web, AnswerPictures.IsWeb(target));

    [Fact]
    public void A_kept_picture_and_a_models_own_image_are_response_events_that_round_trip_and_name_no_member_they_lack()
    {
        ModelEvent[] events =
        [
            new TextDelta("![c](a.png)"),
            new AnswerImage("a.png", "sha256:" + new string('a', 64), 40, 30, "image/png"),
            new AnswerImage("b.png", Problem: AnswerPictureWords.Missing),
            new ImageOutput("image/png", "AAAA"),
            new Stop(StopReason.EndTurn),
        ];

        byte[] encoded = ModelCodec.EncodeEvents(events);
        string json = Encoding.UTF8.GetString(encoded);

        Assert.Equal(events, ModelCodec.DecodeEvents(encoded));
        Assert.Contains("{\"event\":\"answer-image\",\"target\":\"b.png\",\"problem\":", json, StringComparison.Ordinal);
        Assert.Contains("{\"event\":\"image-output\",\"mediaType\":\"image/png\",\"base64\":\"AAAA\"}", json, StringComparison.Ordinal);
    }

    [Fact]
    public void The_command_line_names_each_picture_by_its_file_and_says_a_web_picture_is_not_loaded()
    {
        Assert.Equal("[picture Chart: out/chart.png]", AnswerPictureWords.Cli("Chart", "out/chart.png"));
        Assert.Equal("[picture a.svg]", AnswerPictureWords.Cli(string.Empty, "a.svg"));
        Assert.Equal("[picture an embedded picture]", AnswerPictureWords.Cli(string.Empty, "data:image/png;base64,AAAA"));
        Assert.Equal("[picture https://x.test/a.png (web pictures are not loaded)]", AnswerPictureWords.Cli(string.Empty, "https://x.test/a.png"));
    }
}
