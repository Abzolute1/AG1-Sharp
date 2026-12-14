using Ag1.Domain.StateMachines;
using P = Ag1.Domain.Policy.GoalPhase;
using T = Ag1.Domain.StateMachines.GoalTrigger;

namespace Ag1.Domain.Tests.StateMachines;

/// <summary>
/// AC-4.01: the goal phase machine of design spec §7.3.5, every (phase, trigger) pair (plan revision 43, G1, R1).
/// </summary>
public sealed class GoalMachineTests
{
    /// <summary>The table of §7.3.5 and the batch's G1, transcribed. Every pair not listed is illegal.</summary>
    private static readonly Dictionary<(P Phase, T Trigger), P> Legal = new()
    {
        [(P.Draft, T.StartDirect)] = P.Executing,
        [(P.Draft, T.StartPlanFirst)] = P.Planning,
        [(P.Planning, T.SubmitPlan)] = P.PlanSubmitted,
        [(P.PlanSubmitted, T.AcceptPlan)] = P.Executing,
        [(P.PlanSubmitted, T.RejectPlan)] = P.Planning,
        [(P.Executing, T.Verify)] = P.Verifying,
        [(P.Verifying, T.Execute)] = P.Executing,
        [(P.Verifying, T.Commit)] = P.Committing,
        [(P.Committing, T.Complete)] = P.Completed,
        [(P.Committing, T.RequireReview)] = P.ReviewRequired,
        [(P.Committing, T.RejectCommit)] = P.Executing,
        [(P.Executing, T.Stall)] = P.Stalled,
        [(P.Verifying, T.Stall)] = P.Stalled,
        [(P.Stalled, T.Resume)] = P.Executing,
        [(P.ReviewRequired, T.AcceptReview)] = P.Completed,
        [(P.ReviewRequired, T.ReturnReview)] = P.Executing,
        [(P.Draft, T.Abandon)] = P.Abandoned,
        [(P.Planning, T.Abandon)] = P.Abandoned,
        [(P.PlanSubmitted, T.Abandon)] = P.Abandoned,
        [(P.Executing, T.Abandon)] = P.Abandoned,
        [(P.Verifying, T.Abandon)] = P.Abandoned,
        [(P.Committing, T.Abandon)] = P.Abandoned,
        [(P.Stalled, T.Abandon)] = P.Abandoned,
    };

    [Fact]
    public void The_machine_has_eleven_phases_two_of_them_terminal_and_sixteen_triggers_besides_none()
    {
        P[] phases = Enum.GetValues<P>();

        Assert.Equal(11, phases.Length);
        Assert.Equal(17, Enum.GetValues<T>().Length);
        Assert.Equal([P.Completed, P.Abandoned], phases.Where(GoalMachine.IsTerminal));
        Assert.Equal([P.Planning, P.PlanSubmitted], phases.Where(GoalMachine.IsPlanned));
    }

    [Fact]
    public void Every_phase_and_trigger_pair_behaves_as_the_table_says()
    {
        int pairs = 0;
        foreach (P phase in Enum.GetValues<P>())
        {
            foreach (T trigger in Enum.GetValues<T>())
            {
                Transition<P> transition = GoalMachine.Next(phase, trigger);
                if (Legal.TryGetValue((phase, trigger), out P expected))
                {
                    Assert.True(transition.IsLegal, $"{phase} + {trigger} should be legal");
                    Assert.Equal(expected, transition.State);
                }
                else
                {
                    Assert.False(transition.IsLegal, $"{phase} + {trigger} should be illegal");
                }

                pairs++;
            }
        }

        Assert.Equal(11 * 17, pairs);
        Assert.Equal(23, Legal.Count);
    }

    [Fact]
    public void A_terminal_goal_or_one_awaiting_review_cannot_be_abandoned_and_none_moves_a_goal_out_of_a_terminal_phase()
    {
        Assert.False(GoalMachine.Next(P.ReviewRequired, T.Abandon).IsLegal);
        Assert.All([P.Completed, P.Abandoned, P.None], phase => Assert.All(Enum.GetValues<T>(), trigger => Assert.False(GoalMachine.Next(phase, trigger).IsLegal)));
    }
}
