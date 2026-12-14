using Ag1.Domain.StateMachines;
using S = Ag1.Domain.StateMachines.OperationState;
using T = Ag1.Domain.StateMachines.OperationTrigger;

namespace Ag1.Domain.Tests.StateMachines;

public sealed class OperationMachineTests
{
    /// <summary>The table of design spec §7.3.5, transcribed. Every pair not listed is illegal.</summary>
    private static readonly Dictionary<(S State, T Trigger), S> Legal = new()
    {
        [(S.Proposed, T.Authorize)] = S.Authorized,
        [(S.Proposed, T.RequireApproval)] = S.AwaitingApproval,
        [(S.Proposed, T.Deny)] = S.Denied,
        [(S.Proposed, T.Cancel)] = S.Cancelled,
        [(S.Proposed, T.Void)] = S.Voided,
        [(S.AwaitingApproval, T.Authorize)] = S.Authorized,
        [(S.AwaitingApproval, T.Deny)] = S.Denied,
        [(S.AwaitingApproval, T.Cancel)] = S.Cancelled,
        [(S.AwaitingApproval, T.Expire)] = S.Expired,
        [(S.AwaitingApproval, T.Void)] = S.Voided,
        [(S.Authorized, T.Start)] = S.Started,
        [(S.Authorized, T.Cancel)] = S.Cancelled,
        [(S.Authorized, T.Void)] = S.Voided,
        [(S.Started, T.Succeed)] = S.Succeeded,
        [(S.Started, T.Fail)] = S.Failed,
        [(S.Started, T.Cancel)] = S.Cancelled,
        [(S.Started, T.Interrupt)] = S.Interrupted,
    };

    [Fact]
    public void The_machine_has_four_live_states_seven_terminal_states_and_ten_triggers()
    {
        S[] states = Enum.GetValues<S>();

        Assert.Equal(11, states.Length);
        Assert.Equal(10, Enum.GetValues<T>().Length);
        Assert.Equal(7, states.Count(OperationMachine.IsTerminal));
        Assert.Equal(
            [S.Proposed, S.AwaitingApproval, S.Authorized, S.Started],
            states.Where(static s => !OperationMachine.IsTerminal(s)));
    }

    [Fact]
    public void Every_state_and_trigger_pair_behaves_as_the_table_says()
    {
        int checkedPairs = 0;
        foreach (S state in Enum.GetValues<S>())
        {
            foreach (T trigger in Enum.GetValues<T>())
            {
                Transition<S> transition = OperationMachine.Next(state, trigger);
                if (Legal.TryGetValue((state, trigger), out S expected))
                {
                    Assert.True(transition.IsLegal, $"{state} + {trigger} should be legal");
                    Assert.Equal(expected, transition.State);
                }
                else
                {
                    Assert.False(transition.IsLegal, $"{state} + {trigger} should be illegal");
                }

                checkedPairs++;
            }
        }

        Assert.Equal(110, checkedPairs);
    }

    [Fact]
    public void Terminal_states_accept_no_trigger()
    {
        foreach (S state in Enum.GetValues<S>().Where(OperationMachine.IsTerminal))
        {
            Assert.All(Enum.GetValues<T>(), trigger => Assert.False(OperationMachine.Next(state, trigger).IsLegal));
        }
    }

    [Fact]
    public void Values_outside_the_enumeration_are_illegal()
    {
        Assert.False(OperationMachine.Next((S)999, T.Authorize).IsLegal);
        Assert.False(OperationMachine.Next(S.Proposed, (T)999).IsLegal);
    }

    [Fact]
    public void An_illegal_transition_has_no_state()
    {
        Transition<S> illegal = OperationMachine.Next(S.Succeeded, T.Start);

        Assert.False(illegal.TryGetState(out _));
        Assert.Throws<InvalidOperationException>(() => illegal.State);
        Assert.True(OperationMachine.Next(S.Proposed, T.Deny).TryGetState(out S next));
        Assert.Equal(S.Denied, next);
    }
}
