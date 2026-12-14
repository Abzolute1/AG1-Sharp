using System.Globalization;
using Ag1.Desktop.Presentation.Text;
using FsCheck.Xunit;

namespace Ag1.Desktop.Tests.Text;

/// <summary>
/// The Markdown of a streaming answer (v11 stage B, audit D1): whatever chunks the text arrives in, the document is the one
/// the whole text gives; a block once frozen never changes; no input crashes the parser or makes it slow; and appending costs
/// the chunk and the open block, not the answer so far.
/// </summary>
public sealed class MarkdownDocumentTests
{
    private const string Replay = "(20261203,4211)";

    [Property(MaxTest = 2_000, Replay = Replay, Arbitrary = [typeof(MarkdownCaseArbitrary)])]
    public void Any_split_of_a_text_into_chunks_gives_the_document_of_the_whole_text(MarkdownCase c)
    {
        var document = new MarkdownDocument();
        var shown = new List<MarkdownBlock>();
        document.Changed += (_, args) =>
        {
            // A view that redraws from the first changed block sees exactly the document's blocks, and never a frozen block change.
            Assert.True(args.First >= 0 && args.First <= shown.Count);
            shown.RemoveRange(args.First, shown.Count - args.First);
            shown.AddRange(document.Blocks.Skip(args.First));
        };

        int frozen = 0;
        IReadOnlyList<MarkdownBlock> frozenBlocks = [];
        foreach (string chunk in c.Chunks())
        {
            document.Append(chunk);
            Assert.Equal(frozenBlocks, document.Blocks.Take(frozen));
            frozen = document.Frozen;
            frozenBlocks = [.. document.Blocks.Take(frozen)];
        }

        IReadOnlyList<MarkdownBlock> whole = MarkdownParser.Parse(c.Text);
        Assert.Equal(whole, document.Blocks);
        Assert.Equal(whole, shown);
        Assert.Equal(c.Text, document.ToString());
    }

    [Property(MaxTest = 500, Replay = Replay, Arbitrary = [typeof(MarkdownCaseArbitrary)])]
    public void Updating_to_a_text_that_does_not_go_on_from_the_shown_one_starts_again(MarkdownCase c)
    {
        var document = new MarkdownDocument(c.Text + "\n\nAn ending the background service's words do not have.");

        document.Update(c.Text);

        Assert.Equal(MarkdownParser.Parse(c.Text), document.Blocks);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("**a")]
    [InlineData("_a ")]
    [InlineData("[")]
    [InlineData("[a](")]
    [InlineData("![")]
    [InlineData("`")]
    [InlineData("`` ` ")]
    [InlineData("<")]
    [InlineData("<a")]
    [InlineData("https://e.org/((")]
    [InlineData("\\")]
    [InlineData("~~")]
    [InlineData("> ")]
    [InlineData("- ")]
    [InlineData("  - ")]
    [InlineData("| a ")]
    [InlineData("|-|\n")]
    [InlineData("a\n")]
    [InlineData("```\n")]
    public void A_pathological_text_of_a_hundred_thousand_characters_reads_in_linear_time(string piece)
    {
        // A quadratic reading of 100,000 characters takes minutes; a linear one, milliseconds, or about a second for "[a](", whose
        // every "](" looks up to InlineParser.MaxAddress ahead. 2026-12-11: one reading of it took 7 s while the whole suite ran beside
        // it, whose collections pause this test's threads too. So the bound holds the fastest of three readings, which leaves it room
        // of four and a half times the slowest piece alone.
        TimeSpan fastest = Fastest(string.Concat(Enumerable.Repeat(piece, 100_000 / piece.Length)), out IReadOnlyList<MarkdownBlock> blocks);

        Assert.True(fastest < TimeSpan.FromSeconds(5), $"Reading {piece} took {fastest} at the fastest of three.");
        Assert.NotNull(blocks);
    }

    /// <summary>The fastest of three readings of <paramref name="text"/>: one reading of a few milliseconds can meet a pause of a hundred.</summary>
    private static TimeSpan Fastest(string text, out IReadOnlyList<MarkdownBlock> blocks)
    {
        blocks = [];
        TimeSpan fastest = TimeSpan.MaxValue;
        for (int reading = 0; reading < 3; reading++)
        {
            long started = TimeProvider.System.GetTimestamp();
            blocks = MarkdownParser.Parse(text);
            TimeSpan took = TimeProvider.System.GetElapsedTime(started);
            fastest = took < fastest ? took : fastest;
        }

        return fastest;
    }

    [Theory]
    [InlineData("paragraphs")]
    [InlineData("list")]
    [InlineData("code")]
    public void Appending_a_long_answer_chunk_by_chunk_reads_each_character_a_bounded_number_of_times(string shape)
    {
        string text = Long(shape);
        var document = new MarkdownDocument();

        for (int at = 0; at < text.Length; at += 7)
        {
            document.Append(text.Substring(at, Math.Min(7, text.Length - at)));
        }

        // Read again from the start on every chunk, this answer would be read some 3,000 times over; the open block is all that is.
        Assert.True(document.Read < 40L * text.Length, $"{document.Read:N0} characters read for an answer of {text.Length:N0}.");
        Assert.Equal(MarkdownParser.Parse(text), document.Blocks);
    }

    [Fact]
    public void Blocks_before_the_open_one_are_frozen_and_kept_as_the_same_objects()
    {
        var document = new MarkdownDocument("# Title\n\nFirst paragraph.\n\nSecond");
        MarkdownBlock title = document.Blocks[0];
        int first = -1;
        document.Changed += (_, args) => first = args.First;

        document.Append(" paragraph goes on");

        // The first paragraph is frozen once the line after it is whole: an unfinished line may still turn out to be anything.
        Assert.Equal(1, document.Frozen);
        Assert.Same(title, document.Blocks[0]);
        Assert.Equal(2, first);
        Assert.Equal("Second paragraph goes on", document.Blocks[2].PlainText);
    }

    /// <summary>An answer of about 20,000 characters in one shape.</summary>
    private static string Long(string shape) => shape switch
    {
        "paragraphs" => string.Join("\n\n", Enumerable.Range(1, 200).Select(static index => string.Create(CultureInfo.InvariantCulture, $"Paragraph {index} says something **worth** reading, with `code` and a [link](https://e.org/{index}) in it."))),
        "list" => string.Join('\n', Enumerable.Range(1, 300).Select(static index => string.Create(CultureInfo.InvariantCulture, $"- Item {index}, with *emphasis* and words enough to wrap."))),
        _ => "```csharp\n" + string.Join('\n', Enumerable.Range(1, 600).Select(static index => string.Create(CultureInfo.InvariantCulture, $"var value{index} = Compute({index}); // line"))) + "\n```\nDone.",
    };
}
