using Ag1.Contracts.Events;

namespace Ag1.Contracts.Tests.Events;

/// <summary>
/// A goal's wall-clock budget counts only the time the Host runs and the session is at work (plan departure of 2026-12-03,
/// delegated): not the hours the Host is stopped, not the time between turns, and not the time a question waits for the user.
/// </summary>
public sealed class GoalClockTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Work_in_a_turn_counts_and_the_open_interval_counts_up_to_now()
    {
        var clock = new GoalClock(Start, epoch: 1);

        clock.Step(EventTypes.TurnModelRequested, 1, Start.AddMinutes(10));

        Assert.Equal(10 * 60_000, clock.CountedMs);
        Assert.Equal(15 * 60_000, clock.ElapsedMs(Start.AddMinutes(15), epoch: 1));
    }

    [Fact]
    public void The_hours_the_Host_is_stopped_do_not_count()
    {
        var clock = new GoalClock(Start, epoch: 1);
        clock.Step(EventTypes.TurnModelRequested, 1, Start.AddMinutes(30));

        // The Host stops for a weekend; the next epoch's recovery ends the turn, and the user starts another on Monday.
        clock.Step(EventTypes.TurnEnded, 2, Start.AddHours(60));
        clock.Step(EventTypes.TurnStarted, 2, Start.AddHours(61));
        clock.Step(EventTypes.TurnModelRequested, 2, Start.AddHours(61).AddMinutes(5));

        Assert.Equal(35 * 60_000, clock.CountedMs);
        Assert.Equal(35 * 60_000, clock.ElapsedMs(Start.AddHours(100), epoch: 3));
    }

    [Fact]
    public void The_time_between_turns_and_while_a_question_waits_does_not_count()
    {
        var clock = new GoalClock(Start, epoch: 1);
        clock.Step(EventTypes.ApprovalRequested, 1, Start.AddMinutes(1));
        clock.Step(EventTypes.ApprovalGranted, 1, Start.AddHours(8));
        clock.Step(EventTypes.TurnEnded, 1, Start.AddHours(8).AddMinutes(1));
        long ended = clock.ElapsedMs(Start.AddDays(2), epoch: 1);
        clock.Step(EventTypes.TurnStarted, 1, Start.AddDays(2));
        clock.Step(EventTypes.ApprovalRequested, 1, Start.AddDays(2).AddMinutes(2));

        Assert.Equal(2 * 60_000, ended);
        Assert.False(clock.AtWork);
        Assert.Equal(4 * 60_000, clock.ElapsedMs(Start.AddDays(3), epoch: 1));
    }

    [Fact]
    public void A_clock_that_steps_backwards_between_two_events_counts_no_time_for_the_step_and_never_less_than_before()
    {
        // Break-it pass, 2026-12-11: the system clock is set back an hour while a goal works (a time sync, a dual boot).
        var clock = new GoalClock(Start, epoch: 1);
        clock.Step(EventTypes.TurnModelRequested, 1, Start.AddMinutes(10));
        long before = clock.ElapsedMs(Start.AddMinutes(10), epoch: 1);

        clock.Step(EventTypes.TurnModelRequested, 1, Start.AddMinutes(-50));
        long back = clock.ElapsedMs(Start.AddMinutes(-49), epoch: 1);
        clock.Step(EventTypes.TurnModelRequested, 1, Start.AddMinutes(-40));

        Assert.Equal(10 * 60_000, before);
        Assert.InRange(back, before, before + (60 * 60_000));
        Assert.True(clock.CountedMs >= before, $"{clock.CountedMs} ms counted after the step, {before} before it");
        Assert.True(clock.ElapsedMs(Start.AddMinutes(-30), epoch: 1) >= clock.CountedMs);
    }

    [Fact]
    public void A_question_a_turn_left_open_ends_with_it()
    {
        var clock = new GoalClock(Start, epoch: 1);
        clock.Step(EventTypes.ApprovalRequested, 1, Start.AddMinutes(1));
        clock.Step(EventTypes.TurnEnded, 2, Start.AddHours(3));
        clock.Step(EventTypes.TurnStarted, 2, Start.AddHours(4));

        Assert.True(clock.AtWork);
        Assert.Equal(60_000 + 60_000, clock.ElapsedMs(Start.AddHours(4).AddMinutes(1), epoch: 2));
    }
}
