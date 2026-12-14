using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The transcript layout's arithmetic (the scroll fix of 2026-12-04): a block measured once keeps its height, by identity, until it is
/// measured again; a block never measured stands at a calm estimate; the origin never moves; and nothing above what was laid out moves
/// unless a block there was really measured. The stack layout it replaced moved every unseen block, and its origin, whenever the mean of
/// the last hundred measured blocks changed, which sent the reader back by thousands of pixels in a transcript of one tall prompt and
/// many one-line rows.
/// </summary>
public sealed class BlockPlacesTests
{
    [Fact]
    public void Blocks_stand_one_under_the_other_from_zero_with_the_spacing_between()
    {
        var places = new BlockPlaces(16);
        places.Insert(0, 3);
        object[] blocks = [new(), new(), new()];
        places.Measured(0, blocks[0], 5_000);
        places.Measured(1, blocks[1], 30);
        places.Measured(2, blocks[2], 60);

        Assert.Equal(0, places.Top(0));
        Assert.Equal(5_016, places.Top(1));
        Assert.Equal(5_062, places.Top(2));
        Assert.Equal(5_122, places.Extent);
    }

    [Fact]
    public void A_block_never_measured_takes_the_estimate_and_one_tall_block_does_not_make_every_unseen_block_tall()
    {
        var places = new BlockPlaces(16);
        Assert.Equal(BlockPlaces.FirstEstimate, places.Estimate);
        places.Insert(0, 100);
        places.Measured(0, new object(), 20_000);

        Assert.Equal(BlockPlaces.MostEstimate, places.Estimate);
        places.Measured(1, new object(), 10);
        places.Measured(2, new object(), 10);
        places.Measured(3, new object(), 10);
        Assert.Equal(BlockPlaces.MostEstimate, places.Estimate);
        Assert.False(places.IsMeasured(4));
    }

    [Fact]
    public void Measuring_a_block_moves_only_the_blocks_after_it()
    {
        var places = new BlockPlaces(16);
        places.Insert(0, 50);
        object[] blocks = [.. Enumerable.Range(0, 50).Select(static _ => new object())];
        for (int index = 0; index < 50; index++)
        {
            places.Measured(index, blocks[index], 30);
        }

        double[] before = [.. Enumerable.Range(0, 50).Select(places.Top)];
        Assert.True(places.Measured(20, blocks[20], 130));

        for (int index = 0; index <= 20; index++)
        {
            Assert.Equal(before[index], places.Top(index));
        }

        for (int index = 21; index < 50; index++)
        {
            Assert.Equal(before[index] + 100, places.Top(index));
        }

        Assert.False(places.Measured(20, blocks[20], 130));
    }

    [Fact]
    public void Learning_moves_only_unseen_blocks_after_what_was_laid_out_and_never_those_above()
    {
        var places = new BlockPlaces(16);
        places.Insert(0, 200);

        // The reader opened the transcript in its middle: blocks 100 to 110 were laid out, the rest were never measured.
        for (int index = 100; index <= 110; index++)
        {
            places.Measured(index, new object(), 90);
        }

        double[] above = [.. Enumerable.Range(0, 111).Select(places.Top)];
        Assert.True(places.Learn(110));

        Assert.Equal<double>(above, Enumerable.Range(0, 111).Select(places.Top));
        Assert.Equal(90, places.Height(150));
        Assert.Equal(BlockPlaces.FirstEstimate, places.Height(50));
        Assert.False(places.Learn(110));
    }

    [Fact]
    public void The_estimate_is_taken_when_a_block_arrives_and_kept_while_it_stays_unseen_above()
    {
        var places = new BlockPlaces(16);
        places.Insert(0, 10);
        places.Measured(9, new object(), 200);
        places.Insert(0, 5);

        Assert.Equal(200, places.Height(0));
        Assert.Equal(BlockPlaces.FirstEstimate, places.Height(5));
        double top = places.Top(14);
        places.Measured(14, new object(), 20);
        _ = places.Learn(14);
        Assert.Equal(top, places.Top(14));
    }

    [Fact]
    public void A_block_keeps_its_height_by_identity_across_a_reset_and_blocks_inserted_or_removed_around_it()
    {
        var places = new BlockPlaces(10);
        object kept = new();
        object other = new();
        places.Insert(0, 2);
        places.Measured(0, other, 50);
        places.Measured(1, kept, 700);

        places.Insert(0, 3);
        Assert.Equal(700, places.Height(4));
        places.Remove(0, 2);
        Assert.Equal(700, places.Height(2));

        object fresh = new();
        places.Reset([fresh, kept]);
        Assert.Equal(2, places.Count);
        Assert.Equal(700, places.Height(1));
        Assert.True(places.IsMeasured(1));
        Assert.False(places.IsMeasured(0));
        Assert.Equal(places.Height(0) + 10, places.Top(1));
    }

    [Fact]
    public void A_new_width_keeps_every_height_as_its_blocks_estimate_until_it_is_measured_again()
    {
        var places = new BlockPlaces(16);
        object block = new();
        places.Insert(0, 2);
        places.Measured(0, block, 400);
        double extent = places.Extent;

        places.Rewidth();

        Assert.False(places.IsMeasured(0));
        Assert.Equal(400, places.Height(0));
        Assert.Equal(extent, places.Extent);
        places.Measured(0, block, 300);
        Assert.True(places.IsMeasured(0));
        Assert.Equal(extent - 100, places.Extent);
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(99, 0)]
    [InlineData(100, 1)]
    [InlineData(115, 1)]
    [InlineData(116, 1)]
    [InlineData(150, 2)]
    [InlineData(100_000, 2)]
    public void The_block_at_a_point_is_found_with_the_gap_after_a_block_counting_as_the_next(double y, int expected)
    {
        var places = new BlockPlaces(16);
        places.Insert(0, 3);
        places.Measured(0, new object(), 84);
        places.Measured(1, new object(), 34);
        places.Measured(2, new object(), 34);

        Assert.Equal(expected, places.IndexAt(y));
    }

    [Fact]
    public void Two_thousand_blocks_are_placed_without_measuring_any()
    {
        var places = new BlockPlaces(16);
        places.Insert(0, 2_000);

        Assert.Equal((2_000 * BlockPlaces.FirstEstimate) + (1_999 * 16), places.Extent);
        Assert.Equal(1_000, places.IndexAt(places.Top(1_000) + 1));
    }
}
