using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

public sealed class ImageSelectionTests
{
    [Fact]
    public void A_fast_diagonal_has_no_holes_and_the_request_keeps_its_own_mask()
    {
        var area = new ImageSelection(64, 64);
        Assert.Null(area.Snapshot());
        area.Begin(0, 0, 1, erase: false);
        area.Move(63, 63);
        area.End();
        ReadOnlyMemory<byte> sent = area.Snapshot()!.Value;
        Assert.Equal(area.Count, sent.Span.Count(byte.MaxValue));
        for (int i = 0; i < 64; i++)
        {
            Assert.Equal(255, sent.Span[(i * 64) + i]);
        }

        area.Clear();
        Assert.Null(area.Snapshot());
        Assert.Equal(255, sent.Span[0]);
        area.Undo();
        Assert.True(sent.Span.SequenceEqual(area.Pixels.Span));
        area.Undo();
        Assert.False(area.CanUndo);
        Assert.Null(area.Snapshot());
    }

    [Fact]
    public void Erasing_an_edge_does_not_wrap_to_the_next_row_and_a_repeated_mark_is_one_undo()
    {
        var area = new ImageSelection(15, 10);
        area.Begin(14, 1, 1, erase: false);
        area.Move(100, 1);
        area.End();
        Assert.Equal(4, area.Count);
        Assert.Equal(0, area.Pixels.Span[30]);
        area.Begin(14, 1, 1, erase: false);
        area.End();
        area.Begin(14, 1, 1, erase: true);
        area.End();
        Assert.Equal(0, area.Count);
        area.Undo();
        Assert.Equal(4, area.Count);
        area.Undo();
        Assert.Equal(0, area.Count);
        Assert.False(area.CanUndo);
    }

    [Fact]
    public void Repeated_painting_keeps_the_number_of_undos_bounded()
    {
        var area = new ImageSelection(64, 64);
        for (int x = 1; x <= 57; x += 4)
        {
            area.Begin(x, 8, 1, erase: false);
            area.End();
        }

        int undos = 0;
        while (area.CanUndo)
        {
            area.Undo();
            undos++;
        }

        Assert.Equal(8, undos);
        Assert.True(area.Count > 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => area.Begin(-1, 0, 1, erase: false));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ImageSelection(1536, 1536));
    }
}
