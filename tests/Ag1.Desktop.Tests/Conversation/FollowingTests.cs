using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The follow rule's decisions (AC-6.12, C32; the scroll fix of 2026-12-04). The rule before the fix let go of the end on any change of
/// the view that left it, and followed again on any rest at the end, whoever moved it: a correction the layout made while keeping the
/// reader's place counted as the reader's. Now only the reader's hand, or a request that came with no change of the content, decides.
/// </summary>
public sealed class FollowingTests
{
    [Fact]
    public void A_new_transcript_follows()
    {
        Assert.True(new Following().IsFollowing);
    }

    [Fact]
    public void The_reader_scrolling_up_from_the_end_lets_go()
    {
        var following = new Following();

        Assert.True(following.Moving(offset: 900, scrollable: 1_000, readerHand: true, contentChanged: false));
        Assert.False(following.IsFollowing);
    }

    [Fact]
    public void A_wheel_turned_up_lets_go_before_the_view_moves()
    {
        var following = new Following();

        Assert.True(following.ReaderWentUp());
        Assert.False(following.IsFollowing);
        Assert.False(following.ReaderWentUp());
    }

    [Fact]
    public void A_request_with_no_change_of_the_content_such_as_an_automation_scroll_lets_go()
    {
        var following = new Following();

        Assert.True(following.Moving(offset: 300, scrollable: 1_000, readerHand: false, contentChanged: false));
        Assert.False(following.IsFollowing);
    }

    [Fact]
    public void A_layout_correction_that_moves_the_view_off_the_end_does_not_let_go()
    {
        // The content's height changed (a block re-measured, an estimate replaced) and nobody touched the view: the layout moved it.
        var following = new Following();

        Assert.False(following.Moving(offset: 4_000, scrollable: 6_000, readerHand: false, contentChanged: true));
        Assert.True(following.IsFollowing);
    }

    [Fact]
    public void A_view_held_at_the_end_does_not_let_go()
    {
        var following = new Following();

        Assert.False(following.Moving(offset: 999.5, scrollable: 1_000, readerHand: true, contentChanged: true));
        Assert.True(following.IsFollowing);
    }

    [Theory]
    [InlineData(1_000, true)]
    [InlineData(992, true)]
    [InlineData(991, false)]
    public void A_reader_who_brings_the_view_back_to_the_end_follows_again(double offset, bool follows)
    {
        var following = new Following();
        _ = following.ReaderWentUp();

        Assert.Equal(follows, following.Settled(offset, scrollable: 1_000, readerHand: true, contentChanged: false));
        Assert.Equal(follows, following.IsFollowing);
    }

    [Fact]
    public void A_view_the_layout_alone_put_at_the_end_does_not_follow_again()
    {
        // A reader just above the end; the content below them shrank and the view came to rest at the new end: they did not ask to follow.
        var following = new Following();
        _ = following.ReaderWentUp();

        Assert.False(following.Settled(offset: 2_000, scrollable: 2_000, readerHand: false, contentChanged: true));
        Assert.False(following.IsFollowing);
    }

    [Fact]
    public void Overlapping_wheel_steps_reach_the_end_before_the_final_notification()
    {
        var following = new Following();
        _ = following.ReaderWentUp();

        // An animated step is still in progress. A new line arrives before the rest notification.
        Assert.False(following.ReachedDuringScroll(17_768.9, 17_770, towardEnd: true));
        Assert.True(following.ReachedDuringScroll(17_769.7, 17_770, towardEnd: true));
        Assert.False(following.ReachedDuringScroll(17_770, 17_770, towardEnd: true));
        Assert.False(following.Moving(17_770, 17_794, readerHand: false, contentChanged: true));
        Assert.True(following.IsFollowing);
        Assert.True(following.ReaderWentUp());
        Assert.False(following.ReachedDuringScroll(17_794, 17_794, towardEnd: false));
        Assert.False(following.IsFollowing);
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(992, 1_000, true)]
    [InlineData(999.4, 1_000, true)]
    [InlineData(1_000, 1_000, false)]
    public void Intermediate_movement_alone_does_not_choose_the_end(double offset, double extent, bool down)
    {
        var following = new Following();
        _ = following.ReaderWentUp();

        Assert.False(following.ReachedDuringScroll(offset, extent, down));
        Assert.False(following.IsFollowing);
    }

    [Fact]
    public void Resume_follows_again()
    {
        var following = new Following();
        _ = following.ReaderWentUp();

        Assert.True(following.Resume());
        Assert.True(following.IsFollowing);
        Assert.False(following.Resume());
    }
}
